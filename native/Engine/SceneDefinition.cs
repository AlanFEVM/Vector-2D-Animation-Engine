namespace VectorAnimationEngine;

/// <summary>Captured scene onion-skin settings, used for undo and restart snapshots.</summary>
internal readonly record struct SceneOnionSkinState(bool Enabled, int PreviousFrames, int NextFrames);

internal sealed class SceneLayerDefinition
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Layer";
    public SceneLayerKind Kind { get; internal set; }
    public string ParentLayerId { get; internal set; } = "";
    public string MaskLayerId { get; internal set; } = "";
    public bool Visible { get; set; } = true;
    public LayerBlendMode BlendMode { get; set; } = LayerBlendMode.Normal;
    public int ColorArgb { get; set; } = Color.FromArgb(79, 195, 247).ToArgb();
    public bool Outline { get; set; }
    public float ParallaxDepth { get; internal set; }
    public bool ParallaxEnabled { get; internal set; } = true;
    public McParticleEffect? Particle { get; internal set; }
    internal VectorScene? MaskScene { get; set; }
}

internal sealed record SceneLayerSnapshot
{
    public RectangleF[] ParticleColliders { get; init; } = [];
    public DrawingObjectSnapPointDefinition[] SnapPoints { get; init; } = [];
    public VectorSceneSnapshot? DrawingScene { get; init; }
    public SceneLayerSnapshotItem[] Layers { get; init; } = [];
    public string ActiveLayerId { get; init; } = "";
    public Dictionary<string, string> InstanceLayerIds { get; init; } = new(StringComparer.Ordinal);
}

internal sealed record SceneLayerSnapshotItem(
    string Id,
    string Name,
    bool Visible,
    int ColorArgb,
    bool Outline = false,
    LayerBlendMode BlendMode = LayerBlendMode.Normal)
{
    public SceneLayerKind Kind { get; init; }
    public string ParentLayerId { get; init; } = "";
    public string MaskLayerId { get; init; } = "";
    public VectorSceneSnapshot? MaskScene { get; init; }
    public float ParallaxDepth { get; init; }
    public bool ParallaxEnabled { get; init; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public McParticleEffect? Particle { get; init; }
}

internal sealed partial class SceneDefinition : ITimelineContext, ICompositionDefinition, IEditableSnapPointOwner
{
    internal SceneBlockGrid? BlockGrid { get; set; }
    internal const int MaximumLights = 256;
    internal List<RulerGuide> RulerGuides { get; } = [];

    private readonly AnimationTimeline _timeline;
    internal long TimelineRevision => _timeline.Revision;
    private readonly List<SceneLayerDefinition> _layers = [];
    private readonly List<DrawingObjectInstanceDefinition> _instances = [];
    private readonly List<SceneLightDefinition> _lights = [];
    private readonly IReadOnlyList<SceneLayerDefinition> _layerView;
    private readonly IReadOnlyList<DrawingObjectInstanceDefinition> _instanceView;
    private readonly IReadOnlyList<SceneLightDefinition> _lightView;
    private readonly LayeredInstanceIndex _instanceIndex;
    private SceneDimension _dimension = SceneDimension.TwoD;
    private bool _lightsInitialized;
    private DrawingObjectSnapPointDefinition[] _snapPoints = [];
    public IReadOnlyList<DrawingObjectSnapPointDefinition> SnapPoints => Array.AsReadOnly(_snapPoints);

    DrawingObjectSnapPointDefinition[] IEditableSnapPointOwner.CreateSnapPointSnapshot() => _snapPoints.ToArray();

    void IEditableSnapPointOwner.RestoreSnapPointSnapshot(IEnumerable<DrawingObjectSnapPointDefinition> points)
        => RestoreDrawingSnapPoints(points);

    private void RestoreDrawingSnapPoints(IEnumerable<DrawingObjectSnapPointDefinition> points)
    {
        var restored = points.Take(VectorProject.MaximumSnapPointsPerDrawingObject + 1).ToArray();
        if (restored.Length > VectorProject.MaximumSnapPointsPerDrawingObject
            || restored.Any(point => string.IsNullOrWhiteSpace(point.Id)
                || !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)
                || Math.Abs(point.X) > VectorProject.MaximumSnapPointCoordinate
                || Math.Abs(point.Y) > VectorProject.MaximumSnapPointCoordinate
                || Math.Abs(point.Z) > VectorProject.MaximumSnapPointCoordinate)
            || restored.Select(point => point.Id).Distinct(StringComparer.Ordinal).Count() != restored.Length)
            throw new InvalidDataException("The scene contains invalid snap points.");
        _snapPoints = restored;
    }

    public SceneDefinition(int initialFrameCount = AnimationTimeline.DefaultDuration)
    {
        DrawingScene.CreateEmpty(frameCount: Math.Max(1, initialFrameCount));
        DrawingScene.UsePlayheadForBlankExposure = true;
        DrawingScene.CanMaterializeTimelineTweenLayer = layerId => InstancesInLayer(layerId).Count == 0;
        _timeline = DrawingScene.Timeline;
        _layerView = _layers.AsReadOnly();
        _instanceView = _instances.AsReadOnly();
        _lightView = _lights.AsReadOnly();
        _shotView = _shots.AsReadOnly();
        _instanceIndex = new LayeredInstanceIndex(_instanceView);
        _timeline.ApplyTabGroupLayerOrder = ApplyTabGroupLayerOrder;
        _timeline.AssignTabGroupToLayerBlock = AssignTabGroupToLayerBlock;
        _timeline.EnableShotTabGroup();
        _timeline.IsShotTarget = targetId => FindShot(targetId) is not null;
        var firstLayer = new SceneLayerDefinition { Name = VectorScene.DefaultLayerName(1) };
        _layers.Add(firstLayer);
        DrawingScene.SynchronizeSceneLayers(_layers, firstLayer.Id);
        DrawingScene.ConfigureExternalLayerKeyframeContent((layerId, _) => InstancesInLayer(layerId).Count > 0);
        DrawingScene.ConfigureAdditionalTimelineTargets(() => _lights.Select(light => light.Id)
            .Concat(_shots.Select(shot => shot.Id)).ToArray());
        _timeline.SynchronizeTracks([firstLayer.Id], Math.Max(1, initialFrameCount), populateNewTracks: false);
        _timeline.InsertBlankKeyframe(_timeline.Tracks[0].Id, 0);
    }

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Scene";
    public string Detail { get; set; } = "Scene composition context";
    public bool CanDraw => true;
    public VectorScene DrawingScene { get; } = new();
    public SceneDimension Dimension
    {
        get => _dimension;
        set
        {
            var enteringThreeDimensions = _dimension != SceneDimension.ThreeD
                && value == SceneDimension.ThreeD;
            _dimension = value;
            if (enteringThreeDimensions && !_lightsInitialized) EnsureDefaultLighting();
        }
    }
    public SceneCameraDefinition Camera { get; set; } = new();
    public RectangleF[] ParticleColliders { get; internal set; } = [];
    public IReadOnlyList<SceneLayerDefinition> Layers => _layerView;
    public IReadOnlyList<DrawingObjectInstanceDefinition> Instances => _instanceView;
    internal void WatchPlacements(CompositionWatch watch) => _instanceIndex.Watch(watch);
    public IReadOnlyList<SceneLightDefinition> Lights => _lightView;
    internal bool LightingInitialized => _lightsInitialized;
    internal long LightingRevision { get; private set; }
    public string ActiveLayerId { get; private set; } = "";
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public bool OnionSkinEnabled { get; private set; }
    public int OnionSkinPreviousFrames { get; private set; } = VectorScene.DefaultOnionSkinPreviousFrames;
    public int OnionSkinNextFrames { get; private set; } = VectorScene.DefaultOnionSkinNextFrames;

    public AnimationTimeline Timeline
    {
        get
        {
            SynchronizeTimelineTracks();
            return _timeline;
        }
    }

    public int FrameCount => _timeline.Tracks.Count == 0 ? AnimationTimeline.DefaultDuration : _timeline.Duration;
    public IReadOnlyList<string> TimelineTargetIds => Layers
        .Select(layer => layer.Id)
        .Concat(Lights.Select(light => light.Id))
        .Concat(_shots.Select(shot => shot.Id))
        .ToArray();

    public void SynchronizeTimelineTracks()
    {
        var layersById = NormalizeLayers();
        NormalizeShots();
        using var batchUpdate = _timeline.BeginBatchUpdate();
        _timeline.SynchronizeTracks(TimelineTargetIds, FrameCount, populateNewTracks: false);
        var uncheckedDrawingCels = new HashSet<(string LayerId, int Frame)>();
        var trackIndex = -1;
        foreach (var track in _timeline.Tracks)
        {
            trackIndex++;
            var isShot = FindShot(track.TargetId) is not null;
            if (isShot) track.TabGroupId = AnimationTimeline.ShotTabGroupId;
            else if (track.TabGroupId == AnimationTimeline.ShotTabGroupId) track.TabGroupId = AnimationTimeline.DefaultTabGroupId;
            if (isShot || FindLight(track.TargetId) is not null)
            {
                if (track.Keyframes.Count == 0
                    || track.Keyframes[0].Frame > 0)
                {
                    _timeline.InsertKeyframe(track.Id, 0);
                }
                continue;
            }

            if (track.Keyframes.Count == 0 || track.Keyframes[0].Frame > 0)
            {
                _timeline.InsertBlankKeyframe(track.Id, 0);
            }

            var layer = layersById.GetValueOrDefault(track.TargetId);
            var isMask = layer?.Kind == SceneLayerKind.Mask;
            if (!isMask && _instanceIndex.Any(track.TargetId)) continue;
            // During layer reordering the track and packed arrays may be out of sync.
            var drawingLayer = trackIndex < DrawingScene.LayerCount && DrawingScene.LayerIds[trackIndex] == track.TargetId
                ? trackIndex : -1;
            for (var index = 0; index < track.Keyframes.Count; index++)
            {
                var key = track.Keyframes[index];
                if (!key.HasContent) continue;
                // Removing the final visible face still leaves an editable grid exposure.
                // A blank drawing key would discard the captured (possibly empty) block Cel.
                if (!isMask && key.BlockCel is not null) continue;
                if (isMask)
                {
                    if (!MaskSceneHasContent(layer!.MaskScene, key.Frame))
                        _timeline.InsertBlankKeyframe(track.Id, key.Frame);
                }
                else if (!DrawingScene.TryGetIndexedCelCount(drawingLayer, key.Frame, out var count))
                    uncheckedDrawingCels.Add((track.TargetId, key.Frame));
                else if (count == 0)
                    _timeline.InsertBlankKeyframe(track.Id, key.Frame);
            }
        }

        // Each object proves occupancy of its own Cel. Stop as soon as all
        // populated drawing keys have a matching object.
        for (var index = 0; index < DrawingScene.ObjectCount && uncheckedDrawingCels.Count > 0; index++)
        {
            var layer = DrawingScene.ObjectLayer[index];
            if (layer < DrawingScene.LayerCount)
                uncheckedDrawingCels.Remove((DrawingScene.LayerIds[layer], DrawingScene.ObjectKeyframeFrame[index]));
        }
        foreach (var (layerId, frame) in uncheckedDrawingCels)
            _timeline.InsertBlankKeyframe(_timeline.FindTrackByTargetId(layerId)!.Id, frame);

        SynchronizeMaskSceneDurations(FrameCount);
    }

    public SceneLayerDefinition? FindLayer(string layerId)
    {
        foreach (var layer in _layers)
            if (string.Equals(layer.Id, layerId, StringComparison.Ordinal)) return layer;
        return null;
    }

    public VectorScene? FindMaskScene(string maskLayerId)
    {
        var layer = FindLayer(maskLayerId);
        return layer?.Kind == SceneLayerKind.Mask ? layer.MaskScene : null;
    }

    public VectorScene? ActiveMaskScene() => FindMaskScene(ActiveLayerId);

    public SceneLayerDefinition? GetMaskContentLayer(string maskLayerId)
    {
        return Layers.FirstOrDefault(layer =>
            layer.Kind == SceneLayerKind.Content
            && string.Equals(layer.MaskLayerId, maskLayerId, StringComparison.Ordinal));
    }

    public IReadOnlyList<DrawingObjectInstanceDefinition> InstancesInLayer(string layerId)
    {
        return _instanceIndex.Get(layerId);
    }

    internal int InstanceIndex(string id) => _instanceIndex.IndexOf(id);

    internal DrawingObjectInstanceDefinition? FindInstance(string id)
    {
        var index = InstanceIndex(id);
        return index >= 0 ? _instances[index] : null;
    }

    public SceneLightDefinition? FindLight(string lightId)
    {
        if (string.IsNullOrWhiteSpace(lightId)) return null;
        foreach (var light in _lights)
        {
            if (string.Equals(light.Id, lightId, StringComparison.Ordinal)) return light;
        }
        return null;
    }

    public bool TryEvaluateLightSettings(
        string lightId,
        int frame,
        out SceneLightSettings settings)
    {
        settings = default;
        var light = FindLight(lightId);
        if (light is null || frame < 0) return false;

        var track = _timeline.FindTrackByTargetId(light.Id);
        if (track is null)
        {
            SynchronizeTimelineTracks();
            track = _timeline.FindTrackByTargetId(light.Id);
        }
        var exposure = track?.EvaluateExposure(frame) ?? TimelineExposure.None(frame);
        if (!exposure.HasContent || exposure.SourceKeyframeFrame < 0) return false;

        var tween = track?.EvaluateTween(frame);
        settings = tween is { Kind: TimelineTweenKind.Classic }
            ? SceneLightSettings.Interpolate(
                light.Kind,
                light.EvaluateSettings(tween.Value.StartFrame),
                light.EvaluateSettings(tween.Value.EndFrame),
                tween.Value.ProgressAt(frame))
            : light.EvaluateSettings(exposure.SourceKeyframeFrame);
        return true;
    }

    internal bool AddLight(SceneLightDefinition light)
    {
        ArgumentNullException.ThrowIfNull(light);
        if (_lights.Count >= MaximumLights
            || _lights.Any(candidate => string.Equals(candidate.Id, light.Id, StringComparison.Ordinal))
            || _layers.Any(layer => string.Equals(layer.Id, light.Id, StringComparison.Ordinal))
            || _instances.Any(instance => string.Equals(instance.Id, light.Id, StringComparison.Ordinal)))
        {
            return false;
        }
        _lights.Add(light);
        _lightsInitialized = true;
        MarkLightingChanged();
        SynchronizeTimelineTracks();
        return true;
    }

    internal bool UpdateLight(string lightId, string? name, SceneLightSettings settings)
    {
        return UpdateLightAtFrame(lightId, name, settings, 0);
    }

    internal bool UpdateLightAtFrame(
        string lightId,
        string? name,
        SceneLightSettings settings,
        int frame)
    {
        return UpdateLightAtFrameCore(
            lightId,
            name,
            settings,
            frame,
            refreshTweenMaterializations: true);
    }

    internal bool PreviewLightAtFrame(
        string lightId,
        string? name,
        SceneLightSettings settings,
        int frame)
    {
        return UpdateLightAtFrameCore(
            lightId,
            name,
            settings,
            frame,
            refreshTweenMaterializations: false);
    }

    internal bool RefreshLightTimelineTweenMaterializationsAtEndpoint(
        string lightId,
        int endpointFrame)
    {
        if (string.IsNullOrWhiteSpace(lightId) || endpointFrame < 0) return false;
        SynchronizeTimelineTracks();
        var changed = RefreshLightTimelineTweenMaterializations(
            lightFilter: lightId,
            endpointFrame: endpointFrame);
        if (changed) MarkLightingChanged();
        return changed;
    }

    private bool UpdateLightAtFrameCore(
        string lightId,
        string? name,
        SceneLightSettings settings,
        int frame,
        bool refreshTweenMaterializations)
    {
        if (frame < 0
            || frame == int.MaxValue
            || !SceneLightDefinition.TryNormalizeName(name, out var normalizedName))
        {
            return false;
        }

        var light = FindLight(lightId);
        if (light is null || !settings.IsValid(light.Kind)) return false;
        var nameChanged = !string.Equals(light.Name, normalizedName, StringComparison.Ordinal);
        var settingsChanged = light.EvaluateSettings(frame) != settings;
        if (!nameChanged && !settingsChanged) return false;

        if (settingsChanged)
        {
            SynchronizeTimelineTracks();
            var track = _timeline.FindTrackByTargetId(light.Id);
            if (track is null) return false;
            using var batch = _timeline.BeginBatchUpdate();
            _timeline.InsertKeyframe(track.Id, frame);
        }

        var changed = light.TryApplyAtFrame(normalizedName, settings, frame);
        if (changed) MarkLightingChanged();
        if (changed && settingsChanged && refreshTweenMaterializations)
        {
            RefreshLightTimelineTweenMaterializations(lightFilter: light.Id, endpointFrame: frame);
        }
        return changed;
    }

    internal bool RemoveLight(string lightId)
    {
        if (string.IsNullOrWhiteSpace(lightId)) return false;
        var removed = _lights.RemoveAll(candidate =>
            string.Equals(candidate.Id, lightId, StringComparison.Ordinal)) == 1;
        if (removed)
        {
            _lightsInitialized = true;
            MarkLightingChanged();
            SynchronizeTimelineTracks();
        }
        return removed;
    }

    internal void RestoreLights(
        IEnumerable<SceneLightDefinition>? lights,
        bool lightsWerePresent)
    {
        _lights.Clear();
        if (lights is not null)
        {
            foreach (var light in lights)
            {
                if (_lights.Count >= MaximumLights
                    || _lights.Any(candidate => string.Equals(candidate.Id, light.Id, StringComparison.Ordinal))
                    || _layers.Any(layer => string.Equals(layer.Id, light.Id, StringComparison.Ordinal))
                    || _instances.Any(instance => string.Equals(instance.Id, light.Id, StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException("The scene light snapshot is invalid.");
                }
                _lights.Add(light.Clone());
            }
        }

        _lightsInitialized = lightsWerePresent;
        MarkLightingChanged();
        if (!_lightsInitialized && Dimension == SceneDimension.ThreeD) EnsureDefaultLighting();
        else SynchronizeTimelineTracks();
    }

    private void EnsureDefaultLighting()
    {
        if (_lightsInitialized) return;
        _lights.Clear();
        _lights.Add(SceneLightDefinition.CreateDefaultDirectional());
        _lights.Add(SceneLightDefinition.CreateDefaultAmbient());
        _lightsInitialized = true;
        MarkLightingChanged();
        SynchronizeTimelineTracks();
    }

    internal bool InsertLightTimelineFrame(string lightId, int frame, int count = 1)
    {
        var light = FindLight(lightId);
        if (light is null || frame < 0 || count <= 0) return false;
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(light.Id);
        if (track is null || !_timeline.InsertFrame(track.Id, frame, count)) return false;
        light.InsertStateFrames(frame, count);
        RefreshLightTimelineTweenMaterializations(lightFilter: light.Id);
        MarkLightingChanged();
        return true;
    }

    internal bool RemoveLightTimelineFrame(string lightId, int frame, int count = 1)
    {
        var light = FindLight(lightId);
        if (light is null || frame < 0 || count <= 0) return false;
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(light.Id);
        if (track is null) return false;
        var previousDuration = track.Duration;
        if (!_timeline.RemoveFrame(track.Id, frame, count)) return false;
        light.RemoveStateFrames(frame, previousDuration - track.Duration);
        RefreshLightTimelineTweenMaterializations(lightFilter: light.Id);
        MarkLightingChanged();
        return true;
    }

    internal bool InsertLightTimelineKeyframe(string lightId, int frame)
    {
        var light = FindLight(lightId);
        if (light is null || frame < 0 || frame == int.MaxValue) return false;
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(light.Id);
        if (track is null) return false;

        var settings = TryEvaluateLightSettings(light.Id, frame, out var evaluated)
            ? evaluated
            : light.EvaluateSettings(frame);
        using var batch = _timeline.BeginBatchUpdate();
        var changed = RemoveLightTimelineTweenCrossing(track, frame);
        changed |= _timeline.InsertKeyframe(track.Id, frame);
        changed |= light.SetSettingsAtFrame(frame, settings);
        if (changed) MarkLightingChanged();
        return changed;
    }

    internal bool InsertLightTimelineBlankKeyframe(string lightId, int frame)
    {
        var light = FindLight(lightId);
        if (light is null || frame < 0 || frame == int.MaxValue) return false;
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(light.Id);
        if (track is null) return false;

        using var batch = _timeline.BeginBatchUpdate();
        var changed = RemoveLightTimelineTweenCrossing(track, frame);
        changed |= _timeline.InsertBlankKeyframe(track.Id, frame);
        changed |= light.RemoveStateKeyframe(frame);
        if (changed) MarkLightingChanged();
        return changed;
    }

    internal bool ClearLightTimelineKeyframe(string lightId, int frame)
    {
        var light = FindLight(lightId);
        if (light is null || frame < 0) return false;
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(light.Id);
        if (track is null) return false;

        using var batch = _timeline.BeginBatchUpdate();
        var changed = RemoveLightTimelineTweenCrossing(track, frame);
        changed |= _timeline.ClearKeyframe(track.Id, frame);
        changed |= light.RemoveStateKeyframe(frame);
        if (changed) MarkLightingChanged();
        return changed;
    }

    internal bool CopyLightTimeline(string sourceLightId, string destinationLightId)
    {
        var source = FindLight(sourceLightId);
        var destination = FindLight(destinationLightId);
        if (source is null
            || destination is null
            || ReferenceEquals(source, destination)
            || source.Kind != destination.Kind)
        {
            return false;
        }

        SynchronizeTimelineTracks();
        var snapshot = _timeline.CreateSnapshot();
        var sourceTrack = snapshot.Tracks.FirstOrDefault(track =>
            string.Equals(track.TargetId, source.Id, StringComparison.Ordinal));
        var destinationIndex = Array.FindIndex(snapshot.Tracks, track =>
            string.Equals(track.TargetId, destination.Id, StringComparison.Ordinal));
        if (sourceTrack is null || destinationIndex < 0) return false;

        var destinationTrack = snapshot.Tracks[destinationIndex];
        snapshot.Tracks[destinationIndex] = new AnimationTimelineTrackSnapshot
        {
            Id = destinationTrack.Id,
            TargetId = destination.Id,
            TabGroupId = destinationTrack.TabGroupId,
            IsCollisionTerrain = destinationTrack.IsCollisionTerrain,
            Duration = sourceTrack.Duration,
            Keyframes = sourceTrack.Keyframes.ToArray(),
            Tweens = sourceTrack.Tweens.Select(tween => new TimelineTween(
                tween.StartFrame,
                tween.EndFrame,
                tween.Kind)
            {
                CurveAnchors = tween.CurveAnchors
            }).ToArray()
        };
        _timeline.RestoreSnapshot(snapshot);
        destination.RestoreStateKeyframes(source.StateKeyframes);
        SynchronizeTimelineTracks();
        MarkLightingChanged();
        return true;
    }

    private bool RemoveLightTimelineTweenCrossing(AnimationTimelineTrack track, int frame)
    {
        var tween = track.EvaluateTween(frame);
        return tween is { } span
            && frame > span.StartFrame
            && frame < span.EndFrame
            && _timeline.RemoveTween(track.Id, span.StartFrame, span.EndFrame);
    }

    internal TimelineKeyframeKind ResolveKeyframeKindForLayerContent(
        string layerId,
        TimelineKeyframeKind requestedKind)
    {
        return ResolveKeyframeKindForLayerContent(layerId, requestedKind, frame: -1);
    }

    internal TimelineKeyframeKind ResolveKeyframeKindForLayerContent(
        string layerId,
        TimelineKeyframeKind requestedKind,
        int frame)
    {
        if (FindLight(layerId) is not null) return requestedKind;
        if (FindLayer(layerId)?.Kind == SceneLayerKind.Mask)
        {
            return frame < 0
                ? requestedKind
                : MaskSceneHasContent(layerId, frame)
                    ? TimelineKeyframeKind.Populated
                    : TimelineKeyframeKind.Blank;
        }
        return requestedKind == TimelineKeyframeKind.Populated && InstancesInLayer(layerId).Count == 0
            && !HasDirectDrawingContent(layerId, frame)
            ? TimelineKeyframeKind.Blank
            : requestedKind;
    }

    internal bool InsertMaskTimelineFrame(string maskLayerId, int frame, int count = 1)
    {
        if (frame < 0 || count <= 0) return false;
        return ApplyMaskTimelineMutation(maskLayerId, (maskScene, outerTrack) =>
        {
            var outerChanged = _timeline.InsertFrame(outerTrack.Id, frame, count);
            if (!outerChanged) return (false, false);

            var maskChanged = false;
            for (var layer = 0; layer < maskScene.LayerCount; layer++)
            {
                if (!maskScene.InsertTimelineFrame(layer, frame, count)) return (false, false);
                maskChanged = true;
            }
            return (true, maskChanged);
        });
    }

    internal bool RemoveMaskTimelineFrame(string maskLayerId, int frame, int count = 1)
    {
        if (frame < 0 || count <= 0) return false;
        return ApplyMaskTimelineMutation(maskLayerId, (maskScene, outerTrack) =>
        {
            var outerChanged = _timeline.RemoveFrame(outerTrack.Id, frame, count);
            if (!outerChanged) return (false, false);

            var maskChanged = false;
            for (var layer = 0; layer < maskScene.LayerCount; layer++)
            {
                if (!maskScene.RemoveTimelineFrame(layer, frame, count)) return (false, false);
                maskChanged = true;
            }
            return (true, maskChanged);
        });
    }

    internal bool InsertMaskTimelineKeyframe(string maskLayerId, int frame)
    {
        if (frame < 0) return false;
        return ApplyMaskTimelineMutation(maskLayerId, (maskScene, outerTrack) =>
        {
            var changed = false;
            for (var layer = 0; layer < maskScene.LayerCount; layer++)
            {
                changed |= maskScene.InsertTimelineKeyframe(layer, frame);
            }

            changed |= SetMaskTrackKeyframeKind(
                outerTrack,
                frame,
                MaskSceneHasContent(maskLayerId, frame)
                    ? TimelineKeyframeKind.Populated
                    : TimelineKeyframeKind.Blank);
            return (true, changed);
        });
    }

    internal bool InsertMaskTimelineBlankKeyframe(string maskLayerId, int frame)
    {
        if (frame < 0) return false;
        return ApplyMaskTimelineMutation(maskLayerId, (maskScene, outerTrack) =>
        {
            var changed = false;
            for (var layer = 0; layer < maskScene.LayerCount; layer++)
            {
                changed |= maskScene.InsertTimelineBlankKeyframe(layer, frame);
            }
            changed |= SetMaskTrackKeyframeKind(outerTrack, frame, TimelineKeyframeKind.Blank);
            return (true, changed);
        });
    }

    internal bool ClearMaskTimelineKeyframe(string maskLayerId, int frame)
    {
        if (frame < 0) return false;
        return ApplyMaskTimelineMutation(maskLayerId, (maskScene, outerTrack) =>
        {
            var changed = false;
            for (var layer = 0; layer < maskScene.LayerCount; layer++)
            {
                changed |= maskScene.ClearTimelineKeyframe(layer, frame);
            }
            changed |= _timeline.ClearKeyframe(outerTrack.Id, frame);
            return (true, changed);
        });
    }

    internal bool CopyMaskTimelineFrameFrom(
        SceneDefinition sourceScene,
        string sourceMaskLayerId,
        int sourceFrame,
        string destinationMaskLayerId,
        int destinationFrame)
    {
        ArgumentNullException.ThrowIfNull(sourceScene);
        if (sourceFrame < 0 || destinationFrame < 0) return false;

        sourceScene.SynchronizeTimelineTracks();
        var sourceMaskScene = sourceScene.FindMaskScene(sourceMaskLayerId);
        if (sourceMaskScene is null) return false;
        if (ReferenceEquals(sourceScene, this)
            && string.Equals(sourceMaskLayerId, destinationMaskLayerId, StringComparison.Ordinal)
            && sourceFrame == destinationFrame)
        {
            return false;
        }

        return CopyMaskTimelineFrameFrom(
            sourceMaskScene,
            sourceFrame,
            destinationMaskLayerId,
            destinationFrame);
    }

    internal bool CopyMaskTimelineFrameFrom(
        VectorScene sourceMaskScene,
        int sourceFrame,
        string destinationMaskLayerId,
        int destinationFrame)
    {
        ArgumentNullException.ThrowIfNull(sourceMaskScene);
        if (sourceFrame < 0
            || sourceFrame >= sourceMaskScene.FrameCount
            || destinationFrame < 0)
        {
            return false;
        }

        return ApplyMaskTimelineMutation(destinationMaskLayerId, (destinationMaskScene, outerTrack) =>
        {
            if (sourceMaskScene.LayerCount != destinationMaskScene.LayerCount) return (false, false);

            var changed = false;
            for (var layer = 0; layer < destinationMaskScene.LayerCount; layer++)
            {
                changed |= destinationMaskScene.CopyTimelineFrameFrom(
                    sourceMaskScene,
                    layer,
                    sourceFrame,
                    layer,
                    destinationFrame);
            }

            changed |= SetMaskTrackKeyframeKind(
                outerTrack,
                destinationFrame,
                MaskSceneHasContent(destinationMaskLayerId, destinationFrame)
                    ? TimelineKeyframeKind.Populated
                    : TimelineKeyframeKind.Blank);
            return (true, changed);
        });
    }

    internal bool SynchronizeMaskTimelineContent(string maskLayerId, int frame)
    {
        if (frame < 0) return false;
        return ApplyMaskTimelineMutation(maskLayerId, (maskScene, outerTrack) =>
        {
            var sourceFrames = Enumerable.Range(0, maskScene.LayerCount)
                .Select(layer => maskScene.Timeline.EvaluateTargetExposure(maskScene.LayerIds[layer], frame))
                .Where(exposure => exposure.SourceKind is not null)
                .Select(exposure => exposure.SourceKeyframeFrame)
                .Distinct()
                .ToArray();
            var keyframeFrame = sourceFrames.Length == 1 ? sourceFrames[0] : frame;
            var kind = MaskSceneHasContent(maskLayerId, frame)
                ? TimelineKeyframeKind.Populated
                : TimelineKeyframeKind.Blank;
            return (true, SetMaskTrackKeyframeKind(outerTrack, keyframeFrame, kind));
        });
    }

    public bool IsMaskLayerActive(string maskLayerId, int frame)
    {
        var layer = FindLayer(maskLayerId);
        return layer?.Kind == SceneLayerKind.Mask
            && IsLayerVisible(layer.Id)
            && _timeline.EvaluateTargetExposure(layer.Id, frame).HasContent
            && MaskSceneHasContent(layer.Id, frame);
    }

    public void SetActiveLayer(string layerId)
    {
        NormalizeLayers();
        if (FindLayer(layerId) is not null)
        {
            ActiveLayerId = layerId;
            DrawingScene.ActiveLayer = Math.Max(0, Array.IndexOf(DrawingScene.LayerIds, layerId));
        }
    }

    /// <summary>
    /// True when a scene onion-skin preview should be built: the feature is on,
    /// at least one neighbouring frame is requested, and a visible content layer
    /// exists to draw those neighbours from.
    /// </summary>
    public bool HasOnionSkinPreviewEnabled =>
        OnionSkinEnabled
        && (OnionSkinPreviousFrames > 0 || OnionSkinNextFrames > 0)
        && HasVisibleContentLayer();

    public SceneOnionSkinState CreateOnionSkinState() =>
        new(OnionSkinEnabled, OnionSkinPreviousFrames, OnionSkinNextFrames);

    public void RestoreOnionSkinState(SceneOnionSkinState state)
    {
        OnionSkinEnabled = state.Enabled;
        OnionSkinPreviousFrames = NormalizeOnionSkinFrames(state.PreviousFrames);
        OnionSkinNextFrames = NormalizeOnionSkinFrames(state.NextFrames);
    }

    public bool ToggleOnionSkin() => SetOnionSkinEnabled(!OnionSkinEnabled);

    public bool SetOnionSkinEnabled(bool enabled)
    {
        if (OnionSkinEnabled == enabled) return false;
        OnionSkinEnabled = enabled;
        return true;
    }

    public bool SetOnionSkinRange(int previousFrames, int nextFrames)
    {
        var previous = NormalizeOnionSkinFrames(previousFrames);
        var next = NormalizeOnionSkinFrames(nextFrames);
        if (OnionSkinPreviousFrames == previous && OnionSkinNextFrames == next) return false;
        OnionSkinPreviousFrames = previous;
        OnionSkinNextFrames = next;
        return true;
    }

    private static int NormalizeOnionSkinFrames(int frames) =>
        Math.Clamp(frames, 0, VectorScene.MaximumOnionSkinFrames);

    private bool HasVisibleContentLayer()
    {
        foreach (var layer in _layers)
        {
            if (layer.Kind == SceneLayerKind.Content && IsLayerVisible(layer)) return true;
        }

        return false;
    }

    public bool IsLayerVisible(string layerId) => FindLayer(layerId) is { } layer && IsLayerVisible(layer);

    internal bool IsLayerVisible(SceneLayerDefinition layer) => layer.Visible
        && (layer.ParentLayerId.Length == 0 || ParentLayers(layer).All(parent => parent.Visible));

    public void ToggleLayer(string layerId)
    {
        var layer = FindLayer(layerId);
        if (layer is not null) layer.Visible = !layer.Visible;
    }

    public void SoloLayer(string layerId)
    {
        var active = FindLayer(layerId);
        if (active is null) return;
        var visible = LayerBlock(active).Concat(ParentLayers(active)).ToHashSet();
        foreach (var layer in _layers) layer.Visible = visible.Contains(layer);
    }

    public void ShowAllLayers()
    {
        foreach (var layer in _layers) layer.Visible = true;
    }

    public bool SetLayerVisible(string layerId, bool visible)
    {
        var layer = FindLayer(layerId);
        if (layer is null || layer.Visible == visible) return false;
        layer.Visible = visible;
        return true;
    }

    public bool SetLayerColor(string layerId, Color color)
    {
        var layer = FindLayer(layerId);
        if (layer is null || layer.ColorArgb == color.ToArgb()) return false;
        layer.ColorArgb = color.ToArgb();
        return true;
    }

    public bool SetLayerBlendMode(string layerId, LayerBlendMode blendMode)
    {
        var layer = FindLayer(layerId);
        if (layer is null || !Enum.IsDefined(blendMode) || layer.BlendMode == blendMode) return false;
        layer.BlendMode = blendMode;
        return true;
    }

    public bool SetLayerOutline(string layerId, bool outline)
    {
        var layer = FindLayer(layerId);
        if (layer is null || layer.Outline == outline) return false;
        layer.Outline = outline;
        return true;
    }

    internal bool RenameLayer(VectorProject project, string layerId, string? name)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.OwnsScene(this)) throw new InvalidOperationException("The scene is not owned by this project.");
        var layer = FindLayer(layerId);
        var normalized = name?.Trim();
        if (layer is null || string.IsNullOrWhiteSpace(normalized)) return false;
        normalized = normalized.Length <= 80 ? normalized : normalized[..80];
        if (string.Equals(layer.Name, normalized, StringComparison.Ordinal)) return false;
        layer.Name = normalized;
        return true;
    }

    internal SceneLayerSnapshot CreateLayerSnapshot(IReadOnlySet<string>? projectImageIds = null)
    {
        NormalizeLayers();
        var instanceLayers = _instances.ToDictionary(instance => instance.Id, instance => instance.SceneLayerId, StringComparer.Ordinal);
        return new SceneLayerSnapshot
        {
            DrawingScene = DrawingScene.CreateSnapshot(),
            ParticleColliders = ParticleColliders.ToArray(),
            SnapPoints = _snapPoints.ToArray(),
            Layers = _layers.Select(layer => new SceneLayerSnapshotItem(
                layer.Id,
                layer.Name,
                layer.Visible,
                layer.ColorArgb,
                layer.Outline,
                layer.BlendMode)
            {
                Kind = layer.Kind,
                ParentLayerId = layer.ParentLayerId,
                MaskLayerId = layer.MaskLayerId,
                MaskScene = layer.MaskScene?.CreateSnapshot(),
                Particle = ParticleSnapshot(layer.Particle),
                ParallaxDepth = layer.ParallaxDepth,
                ParallaxEnabled = layer.ParallaxEnabled
            }).ToArray(),
            ActiveLayerId = ActiveLayerId,
            InstanceLayerIds = instanceLayers
        };

        McParticleEffect? ParticleSnapshot(McParticleEffect? effect)
        {
            if (effect?.ArtworkLayerId is { } source && FindLayer(source) is not { Kind: SceneLayerKind.Content, Particle: null })
                effect = effect with { ArtworkLayerId = null };
            return projectImageIds is null ? effect : effect?.ForProjectSnapshot(projectImageIds, instanceLayers);
        }
    }

    internal void RestoreLayerSnapshot(SceneLayerSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        McParticleEffect.ValidateSnapshot(snapshot);
        ParticleColliders = snapshot.ParticleColliders.ToArray();
        RestoreDrawingSnapPoints(snapshot.SnapPoints);
        if (snapshot.DrawingScene is not null) DrawingScene.RestoreSnapshot(snapshot.DrawingScene);
        else DrawingScene.CreateEmpty();
        _layers.Clear();
        foreach (var layer in snapshot.Layers)
        {
            if (string.IsNullOrWhiteSpace(layer.Id) || _layers.Any(item => string.Equals(item.Id, layer.Id, StringComparison.Ordinal))) continue;
            _layers.Add(new SceneLayerDefinition
            {
                Id = layer.Id,
                Name = layer.Name,
                Visible = layer.Visible,
                BlendMode = Enum.IsDefined(layer.BlendMode) ? layer.BlendMode : LayerBlendMode.Normal,
                ColorArgb = layer.ColorArgb,
                Outline = layer.Outline,
                Kind = Enum.IsDefined(layer.Kind) ? layer.Kind : SceneLayerKind.Content,
                ParentLayerId = layer.ParentLayerId ?? "",
                MaskLayerId = layer.MaskLayerId ?? "",
                MaskScene = RestoreMaskScene(layer.Kind, layer.MaskScene),
                Particle = layer.Particle,
                ParallaxDepth = float.IsFinite(layer.ParallaxDepth)
                    ? Math.Clamp(layer.ParallaxDepth, -SceneShotSettings.MaximumPosition, SceneShotSettings.MaximumPosition) : 0,
                ParallaxEnabled = layer.ParallaxEnabled
            });
        }

        foreach (var instance in _instances)
        {
            instance.SceneLayerId = snapshot.InstanceLayerIds.GetValueOrDefault(instance.Id, "");
        }
        _instanceIndex.Invalidate();

        ActiveLayerId = snapshot.ActiveLayerId;
        NormalizeLayers();
        NormalizeShots();
    }

    internal SceneLayerDefinition AddLayer(VectorProject project, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.OwnsScene(this)) throw new InvalidOperationException("The scene is not owned by this project.");

        NormalizeLayers();
        var layer = new SceneLayerDefinition
        {
            Name = string.IsNullOrWhiteSpace(name) ? VectorScene.DefaultLayerName(_layers.Count + 1) : name.Trim(),
            ColorArgb = DefaultLayerColor(_layers.Count).ToArgb()
        };
        _layers.Add(layer);
        ActiveLayerId = layer.Id;
        SynchronizeTimelineTracks();
        _timeline.RefreshTabGroupLayerOrder();
        return layer;
    }

    internal SceneLayerDefinition? AddMaskLayer(
        VectorProject project,
        string contentLayerId,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.OwnsScene(this)) throw new InvalidOperationException("The scene is not owned by this project.");

        NormalizeLayers();
        var contentLayer = FindLayer(contentLayerId);
        if (contentLayer?.Kind != SceneLayerKind.Content) return null;

        if (!string.IsNullOrWhiteSpace(contentLayer.MaskLayerId))
        {
            var existing = FindLayer(contentLayer.MaskLayerId);
            if (existing?.Kind == SceneLayerKind.Mask)
            {
                return null;
            }
            contentLayer.MaskLayerId = "";
        }

        var contentIndex = _layers.IndexOf(contentLayer);
        var maskLayer = new SceneLayerDefinition
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"Mask {_layers.Count + 1:0000}" : name.Trim(),
            Kind = SceneLayerKind.Mask,
            ParentLayerId = contentLayer.ParentLayerId,
            ColorArgb = DefaultLayerColor(contentIndex).ToArgb(),
            ParallaxDepth = contentLayer.ParallaxDepth,
            ParallaxEnabled = contentLayer.ParallaxEnabled,
            MaskScene = CreateMaskScene(FrameCount)
        };
        _layers.Insert(Math.Max(0, contentIndex), maskLayer);
        contentLayer.MaskLayerId = maskLayer.Id;
        ActiveLayerId = maskLayer.Id;
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(maskLayer.Id);
        if (track is not null) _timeline.InsertBlankKeyframe(track.Id, 0);
        if (_timeline.TabGroupOrderingEnabled && track is not null
            && _timeline.FindTrackByTargetId(contentLayer.Id) is { } contentTrack)
            _timeline.SetTrackTabGroup(track.Id, contentTrack.TabGroupId);
        _timeline.RefreshTabGroupLayerOrder();
        return maskLayer;
    }

    internal bool SetLayerMask(string contentLayerId, string maskLayerId)
    {
        NormalizeLayers();
        var contentLayer = FindLayer(contentLayerId);
        var maskLayer = FindLayer(maskLayerId);
        if (contentLayer?.Kind != SceneLayerKind.Content || maskLayer?.Kind != SceneLayerKind.Mask
            || contentLayer.ParentLayerId != maskLayer.ParentLayerId) return false;

        var changed = false;
        foreach (var layer in _layers)
        {
            if (ReferenceEquals(layer, contentLayer)
                || layer.Kind != SceneLayerKind.Content
                || !string.Equals(layer.MaskLayerId, maskLayer.Id, StringComparison.Ordinal))
            {
                continue;
            }

            layer.MaskLayerId = "";
            changed = true;
        }

        if (!string.Equals(contentLayer.MaskLayerId, maskLayer.Id, StringComparison.Ordinal))
        {
            contentLayer.MaskLayerId = maskLayer.Id;
            maskLayer.ParallaxDepth = contentLayer.ParallaxDepth;
            maskLayer.ParallaxEnabled = contentLayer.ParallaxEnabled;
            changed = true;
        }
        return changed;
    }

    internal bool ClearLayerMask(string contentLayerId)
    {
        NormalizeLayers();
        var contentLayer = FindLayer(contentLayerId);
        if (contentLayer?.Kind != SceneLayerKind.Content || string.IsNullOrWhiteSpace(contentLayer.MaskLayerId)) return false;
        contentLayer.MaskLayerId = "";
        return true;
    }

    internal bool MoveLayerOutOfMask(VectorProject project, string contentLayerId)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.OwnsScene(this)) throw new InvalidOperationException("The scene is not owned by this project.");

        NormalizeLayers();
        var contentLayer = FindLayer(contentLayerId);
        var maskLayer = contentLayer?.Kind == SceneLayerKind.Content
            ? FindLayer(contentLayer.MaskLayerId)
            : null;
        if (contentLayer is null || maskLayer?.Kind != SceneLayerKind.Mask) return false;

        contentLayer.MaskLayerId = "";
        _layers.Remove(contentLayer);
        var maskIndex = _layers.IndexOf(maskLayer);
        _layers.Insert(Math.Clamp(maskIndex + 1, 0, _layers.Count), contentLayer);
        SynchronizeTimelineTracks();
        return true;
    }

    internal bool MoveLayer(VectorProject project, string layerId, int destinationIndex)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.OwnsScene(this)) throw new InvalidOperationException("The scene is not owned by this project.");

        NormalizeLayers();
        var sourceIndex = _layers.FindIndex(layer => string.Equals(layer.Id, layerId, StringComparison.Ordinal));
        destinationIndex = Math.Clamp(destinationIndex, 0, _layers.Count - 1);
        if (sourceIndex < 0 || sourceIndex == destinationIndex) return false;

        var layer = _layers[sourceIndex];
        var target = _layers[destinationIndex];
        if (layer.Kind == SceneLayerKind.Folder || target.Kind == SceneLayerKind.Folder
            || layer.ParentLayerId.Length > 0 || target.ParentLayerId.Length > 0)
        {
            return MoveFolderLayerBlock(layerId, target.Id, after: sourceIndex < destinationIndex, inside: false);
        }
        _layers.RemoveAt(sourceIndex);
        _layers.Insert(destinationIndex, layer);
        SynchronizeTimelineTracks();
        _timeline.RefreshTabGroupLayerOrder();
        return true;
    }

    internal DrawingObjectInstanceDefinition[] CreateInstanceSnapshot()
    {
        return _instances.Select(instance => instance.Clone()).ToArray();
    }

    internal void RestoreInstanceSnapshot(IEnumerable<DrawingObjectInstanceDefinition> instances)
    {
        ArgumentNullException.ThrowIfNull(instances);
        _instances.Clear();
        _instances.AddRange(instances.Select(instance => instance.Clone()));
        _instanceIndex.Invalidate();
        SynchronizeTimelineTracks();
    }

    internal bool CanCreateTimelineTween(
        string layerId,
        int startFrame,
        int endFrame,
        TimelineTweenKind kind,
        out string error)
    {
        var drawingLayer = Array.IndexOf(DrawingScene.LayerIds, layerId);
        if (drawingLayer >= 0 && HasDirectDrawingContent(layerId, -1))
        {
            if (InstancesInLayer(layerId).Count > 0)
            {
                error = "Separate drawing shapes and symbol instances into different layers before creating a tween.";
                return false;
            }
            return DrawingScene.CanCreateTimelineTween(drawingLayer, startFrame, endFrame, kind, out error);
        }
        if (FindLight(layerId) is not null)
        {
            return TryResolveLightTimelineTween(
                layerId,
                startFrame,
                endFrame,
                kind,
                out _,
                out _,
                out error);
        }

        if (FindShot(layerId) is not null)
        {
            return TryResolveShotTimelineTween(
                layerId,
                startFrame,
                endFrame,
                kind,
                out _,
                out _,
                out error);
        }

        return TryResolveInstanceTimelineTween(
            layerId,
            startFrame,
            endFrame,
            kind,
            out _,
            out _,
            out error);
    }

    internal bool TryCreateTimelineTween(
        string layerId,
        int startFrame,
        int endFrame,
        TimelineTweenKind kind,
        out string error)
    {
        var drawingLayer = Array.IndexOf(DrawingScene.LayerIds, layerId);
        if (drawingLayer >= 0 && HasDirectDrawingContent(layerId, -1))
        {
            if (!CanCreateTimelineTween(layerId, startFrame, endFrame, kind, out error)) return false;
            return DrawingScene.TryCreateTimelineTween(drawingLayer, startFrame, endFrame, kind, out error);
        }
        if (FindLight(layerId) is not null)
        {
            return TryCreateLightTimelineTween(layerId, startFrame, endFrame, kind, out error);
        }

        if (FindShot(layerId) is not null)
        {
            return TryCreateShotTimelineTween(layerId, startFrame, endFrame, kind, out error);
        }

        if (!TryResolveInstanceTimelineTween(
                layerId,
                startFrame,
                endFrame,
                kind,
                out var track,
                out var instance,
                out error))
        {
            return false;
        }

        startFrame = Math.Max(0, startFrame);
        endFrame = Math.Min(track.Duration - 1, endFrame);
        var source = instance.EvaluateState(startFrame);
        var target = instance.EvaluateState(endFrame);
        var timelineSnapshot = _timeline.CreateSnapshot();
        var instanceSnapshot = CreateInstanceSnapshot();
        try
        {
            using var batch = _timeline.BeginBatchUpdate();
            InstanceTimelineMaterialization.InsertLinearFrames(
                _timeline, track.Id, instance, startFrame, endFrame, source, target);

            if (!_timeline.TryCreateTween(track.Id, startFrame, endFrame, kind, out var validation))
            {
                throw new InvalidOperationException($"The tween span is invalid ({validation}).");
            }

            return true;
        }
        catch (Exception exception)
        {
            RestoreInstanceSnapshot(instanceSnapshot);
            _timeline.RestoreSnapshot(timelineSnapshot);
            SynchronizeTimelineTracks();
            error = exception.Message;
            return false;
        }
    }

    internal bool ReplaceTimelineTweenCurve(
        string layerId,
        int startFrame,
        int endFrame,
        IEnumerable<TweenCurveAnchor> anchors)
    {
        var drawingLayer = Array.IndexOf(DrawingScene.LayerIds, layerId);
        if (drawingLayer >= 0 && HasDirectDrawingContent(layerId, -1))
            return DrawingScene.ReplaceTimelineTweenCurve(drawingLayer, startFrame, endFrame, anchors);
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(layerId);
        var light = FindLight(layerId);
        var shot = FindShot(layerId);
        if ((light is null && shot is null && FindLayer(layerId)?.Kind != SceneLayerKind.Content)
            || track is null
            || !_timeline.ReplaceTweenCurve(track.Id, startFrame, endFrame, anchors))
        {
            return false;
        }

        if (light is not null)
        {
            RefreshLightTimelineTweenMaterializations(lightFilter: light.Id);
            MarkLightingChanged();
        }
        else if (shot is not null)
        {
            RefreshShotTimelineTweenMaterializations(shotFilter: shot.Id);
            MarkShotsChanged();
        }
        else RefreshInstanceTimelineTweenMaterializations(layerFilter: layerId);
        return true;
    }

    internal bool RemoveTimelineTween(string layerId, int startFrame, int endFrame)
    {
        var drawingLayer = Array.IndexOf(DrawingScene.LayerIds, layerId);
        if (drawingLayer >= 0 && HasDirectDrawingContent(layerId, -1))
            return DrawingScene.RemoveTimelineTween(drawingLayer, startFrame, endFrame);
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(layerId);
        var tween = track?.Tweens.FirstOrDefault(item =>
            item.StartFrame == startFrame
            && item.EndFrame == endFrame);
        var shot = FindShot(layerId);
        if ((FindLayer(layerId)?.Kind != SceneLayerKind.Content && FindLight(layerId) is null && shot is null)
            || track is null
            || tween is not { IsValid: true } span)
        {
            return false;
        }

        var light = FindLight(layerId);
        IReadOnlyList<DrawingObjectInstanceDefinition> instances =
            light is null && shot is null ? InstancesInLayer(layerId) : [];
        using var batch = _timeline.BeginBatchUpdate();
        if (!_timeline.RemoveTween(track.Id, startFrame, endFrame)) return false;

        for (var frame = span.StartFrame + 1; frame < span.EndFrame; frame++)
        {
            if (light is not null) light.RemoveStateKeyframe(frame);
            else if (shot is not null) shot.RemoveStateKeyframe(frame);
            else foreach (var instance in instances) instance.RemoveStateKeyframe(frame);
            _timeline.ClearKeyframe(track.Id, frame);
        }

        if (light is not null) MarkLightingChanged();
        if (shot is not null) MarkShotsChanged();
        return true;
    }

    internal bool RefreshTimelineTweenMaterializationsAtEndpointFrame(int frame)
    {
        var instanceChanged = RefreshInstanceTimelineTweenMaterializations(endpointFrame: frame);
        var lightChanged = RefreshLightTimelineTweenMaterializations(endpointFrame: frame);
        if (lightChanged) MarkLightingChanged();
        var drawingChanged = DrawingScene.RefreshTimelineTweenMaterializationsAtEndpointFrame(frame);
        return instanceChanged || lightChanged || drawingChanged;
    }

    internal bool RefreshInstanceTimelineTweenMaterializationsInLayer(string layerId)
    {
        if (FindLight(layerId) is not null)
        {
            var changed = RefreshLightTimelineTweenMaterializations(lightFilter: layerId);
            if (changed) MarkLightingChanged();
            return changed;
        }

        return RefreshInstanceTimelineTweenMaterializations(layerFilter: layerId);
    }

    private bool TryCreateLightTimelineTween(
        string lightId,
        int startFrame,
        int endFrame,
        TimelineTweenKind kind,
        out string error)
    {
        if (!TryResolveLightTimelineTween(
                lightId,
                startFrame,
                endFrame,
                kind,
                out var track,
                out var light,
                out error))
        {
            return false;
        }

        startFrame = Math.Max(0, startFrame);
        endFrame = Math.Min(track.Duration - 1, endFrame);
        var source = light.EvaluateSettings(startFrame);
        var target = light.EvaluateSettings(endFrame);
        var timelineSnapshot = _timeline.CreateSnapshot();
        var lightSnapshot = light.Clone();
        try
        {
            using var batch = _timeline.BeginBatchUpdate();
            for (var frame = startFrame + 1; frame < endFrame; frame++)
            {
                if (!_timeline.InsertKeyframe(track.Id, frame))
                {
                    throw new InvalidOperationException("The tween span could not create an intermediate keyframe.");
                }

                light.SetSettingsAtFrame(
                    frame,
                    SceneLightSettings.Interpolate(
                        light.Kind,
                        source,
                        target,
                        (float)(frame - startFrame) / (endFrame - startFrame)));
            }

            if (!_timeline.TryCreateTween(track.Id, startFrame, endFrame, kind, out var validation))
            {
                throw new InvalidOperationException($"The tween span is invalid ({validation}).");
            }

            MarkLightingChanged();
            return true;
        }
        catch (Exception exception)
        {
            light.RestoreFrom(lightSnapshot);
            _timeline.RestoreSnapshot(timelineSnapshot);
            SynchronizeTimelineTracks();
            error = exception.Message;
            return false;
        }
    }

    private bool TryResolveLightTimelineTween(
        string lightId,
        int startFrame,
        int endFrame,
        TimelineTweenKind kind,
        out AnimationTimelineTrack track,
        out SceneLightDefinition light,
        out string error)
    {
        track = null!;
        light = null!;
        error = string.Empty;
        var resolvedLight = FindLight(lightId);
        if (resolvedLight is null)
        {
            error = "Select a light layer.";
            return false;
        }
        light = resolvedLight;

        if (kind != TimelineTweenKind.Classic)
        {
            error = "Light layers support Classic tweens only.";
            return false;
        }

        SynchronizeTimelineTracks();
        var resolvedTrack = _timeline.FindTrackByTargetId(light.Id);
        if (resolvedTrack is null)
        {
            error = "The selected light has no timeline track.";
            return false;
        }
        track = resolvedTrack;

        startFrame = Math.Max(0, startFrame);
        endFrame = Math.Min(track.Duration - 1, endFrame);
        if (endFrame <= startFrame)
        {
            error = "Select a span containing a start and end frame.";
            return false;
        }

        var startExposure = track.EvaluateExposure(startFrame);
        var endExposure = track.EvaluateExposure(endFrame);
        if (!startExposure.IsKeyframe || !endExposure.IsKeyframe
            || !startExposure.HasContent || !endExposure.HasContent)
        {
            error = "Both ends of the span must be populated keyframes.";
            return false;
        }

        if (track.Keyframes.Any(keyframe =>
                keyframe.Frame > startFrame
                && keyframe.Frame < endFrame))
        {
            error = "Remove intermediate keyframes before creating a tween.";
            return false;
        }

        if (!track.CanCreateTween(startFrame, endFrame, kind, out var validation))
        {
            error = $"The tween span is invalid ({validation}).";
            return false;
        }

        return true;
    }

    private bool TryResolveInstanceTimelineTween(
        string layerId,
        int startFrame,
        int endFrame,
        TimelineTweenKind kind,
        out AnimationTimelineTrack track,
        out DrawingObjectInstanceDefinition instance,
        out string error)
    {
        track = null!;
        instance = null!;
        error = string.Empty;
        if (FindLayer(layerId)?.Kind != SceneLayerKind.Content)
        {
            error = "Select a drawing layer.";
            return false;
        }

        SynchronizeTimelineTracks();
        var resolvedTrack = _timeline.FindTrackByTargetId(layerId);
        if (resolvedTrack is null)
        {
            error = "The selected layer has no timeline track.";
            return false;
        }
        track = resolvedTrack;

        startFrame = Math.Max(0, startFrame);
        endFrame = Math.Min(track.Duration - 1, endFrame);
        if (endFrame <= startFrame)
        {
            error = "Select a span containing a start and end frame.";
            return false;
        }

        var startExposure = track.EvaluateExposure(startFrame);
        var endExposure = track.EvaluateExposure(endFrame);
        if (!startExposure.IsKeyframe || !endExposure.IsKeyframe
            || !startExposure.HasContent || !endExposure.HasContent)
        {
            error = "Both ends of the span must be populated keyframes.";
            return false;
        }

        if (track.Keyframes.Any(keyframe =>
                keyframe.Frame > startFrame
                && keyframe.Frame < endFrame))
        {
            error = "Remove intermediate keyframes before creating a tween.";
            return false;
        }

        if (!track.CanCreateTween(startFrame, endFrame, kind, out var validation))
        {
            error = $"The tween span is invalid ({validation}).";
            return false;
        }

        if (kind == TimelineTweenKind.Shape)
        {
            error = "Shape tweens do not support symbol instances.";
            return false;
        }

        var instances = InstancesInLayer(layerId);
        if (instances.Count != 1)
        {
            error = "Classic tweens require exactly one symbol instance on an instance layer.";
            return false;
        }

        instance = instances[0];
        return true;
    }

    private bool RefreshInstanceTimelineTweenMaterializations(
        string? layerFilter = null,
        int? endpointFrame = null)
    {
        var changed = false;
        foreach (var layer in Layers)
        {
            if (layer.Kind != SceneLayerKind.Content
                || layerFilter is not null
                    && !string.Equals(layer.Id, layerFilter, StringComparison.Ordinal))
            {
                continue;
            }

            var track = _timeline.FindTrackByTargetId(layer.Id);
            var instances = InstancesInLayer(layer.Id);
            if (track is null || instances.Count != 1) continue;
            foreach (var tween in track.Tweens)
            {
                if (tween.Kind != TimelineTweenKind.Classic
                    || endpointFrame is { } endpoint
                        && tween.StartFrame != endpoint
                        && tween.EndFrame != endpoint)
                {
                    continue;
                }

                changed |= InstanceTimelineMaterialization.RefreshFrames(instances[0], tween);
            }
        }

        return changed;
    }

    private bool RefreshLightTimelineTweenMaterializations(
        string? lightFilter = null,
        int? endpointFrame = null)
    {
        var changed = false;
        foreach (var light in Lights)
        {
            if (lightFilter is not null
                && !string.Equals(light.Id, lightFilter, StringComparison.Ordinal))
            {
                continue;
            }

            var track = _timeline.FindTrackByTargetId(light.Id);
            if (track is null) continue;
            foreach (var tween in track.Tweens)
            {
                if (tween.Kind != TimelineTweenKind.Classic
                    || endpointFrame is { } endpoint
                        && tween.StartFrame != endpoint
                        && tween.EndFrame != endpoint)
                {
                    continue;
                }

                var source = light.EvaluateSettings(tween.StartFrame);
                var target = light.EvaluateSettings(tween.EndFrame);
                for (var frame = tween.StartFrame + 1; frame < tween.EndFrame; frame++)
                {
                    var exposure = track.EvaluateExposure(frame);
                    if (!exposure.IsKeyframe || !exposure.HasContent) continue;
                    changed |= light.SetSettingsAtFrame(
                        frame,
                        SceneLightSettings.Interpolate(
                            light.Kind,
                            source,
                            target,
                            tween.ProgressAt(frame)));
                }
            }
        }

        return changed;
    }

    internal bool RemoveLayers(VectorProject project, IEnumerable<string> layerIds)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(layerIds);
        if (!project.OwnsScene(this)) throw new InvalidOperationException("The scene is not owned by this project.");

        NormalizeLayers();
        var removedIds = layerIds
            .Where(layerId => FindLayer(layerId) is not null)
            .ToHashSet(StringComparer.Ordinal);
        if (removedIds.Count == 0) return false;

        foreach (var contentLayer in _layers.Where(layer =>
                     layer.Kind == SceneLayerKind.Content
                     && removedIds.Contains(layer.Id)))
        {
            if (!string.IsNullOrWhiteSpace(contentLayer.MaskLayerId)) removedIds.Add(contentLayer.MaskLayerId);
        }

        if (removedIds.Count >= _layers.Count
            || !_layers.Any(layer => layer.Kind == SceneLayerKind.Content && !removedIds.Contains(layer.Id)))
        {
            return false;
        }

        var oldLayers = _layers.ToArray();
        var oldActiveIndex = Array.FindIndex(oldLayers, layer => string.Equals(layer.Id, ActiveLayerId, StringComparison.Ordinal));
        if (_instances.RemoveAll(instance => removedIds.Contains(instance.SceneLayerId)) > 0)
        {
            _instanceIndex.Invalidate();
        }
        foreach (var layer in _layers)
        {
            while (removedIds.Contains(layer.ParentLayerId))
            {
                layer.ParentLayerId = FindLayer(layer.ParentLayerId)?.ParentLayerId ?? "";
            }
        }
        _layers.RemoveAll(layer => removedIds.Contains(layer.Id));
        PruneShotLayerReferences(removedIds);
        foreach (var contentLayer in _layers.Where(layer => layer.Kind == SceneLayerKind.Content))
        {
            if (removedIds.Contains(contentLayer.MaskLayerId)) contentLayer.MaskLayerId = "";
        }
        if (FindLayer(ActiveLayerId) is null)
        {
            var nearest = oldLayers
                .Select((layer, index) => (layer, index))
                .Where(item => !removedIds.Contains(item.layer.Id))
                .MinBy(item => Math.Abs(item.index - Math.Max(0, oldActiveIndex)));
            ActiveLayerId = nearest.layer.Id;
        }
        SynchronizeTimelineTracks();
        return true;
    }

    internal void AddInstance(VectorProject project, DrawingObjectInstanceDefinition instance)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(instance);
        NormalizeLayers();
        if (!project.OwnsScene(this)
            || !project.ContainsDrawingObject(instance.DrawingObjectId)
            || string.IsNullOrWhiteSpace(instance.Id)
            || _instances.Any(item => string.Equals(item.Id, instance.Id, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("The scene instance reference or identifier is invalid for this project.");
        }

        instance.SceneLayerId = ResolveContentLayerId(instance.SceneLayerId);
        _instances.Add(instance);
        _instanceIndex.Invalidate();
        SynchronizeTimelineTracks();
        var track = _timeline.FindTrackByTargetId(instance.SceneLayerId);
        if (track is not null && !track.EvaluateExposure(0).HasContent)
        {
            _timeline.InsertKeyframe(track.Id, 0);
        }
    }

    internal void RestoreProjectInstances(
        VectorProject project, IReadOnlySet<string> drawingObjectIds, IReadOnlyList<DrawingObjectInstanceDefinition> instances)
    {
        if (!project.OwnsScene(this) || _instances.Count != 0)
            throw new InvalidOperationException("Project instances require an empty scene owned by the project.");

        var layersById = NormalizeLayers();
        var instanceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            if (!drawingObjectIds.Contains(instance.DrawingObjectId)
                || string.IsNullOrWhiteSpace(instance.Id) || !instanceIds.Add(instance.Id))
                throw new InvalidOperationException("The scene instance reference or identifier is invalid for this project.");
            if (layersById.GetValueOrDefault(instance.SceneLayerId ?? "")?.Kind != SceneLayerKind.Content)
                instance.SceneLayerId = ResolveContentLayerId(instance.SceneLayerId);
        }

        foreach (var layer in _layers)
        {
            if (layer.Particle is not { } effect) continue;
            if (effect.InstanceId is { } target && !instanceIds.Contains(target)
                || effect.TextureId is { } texture && project.FindImageAsset(texture) is null)
                throw new InvalidDataException($"Missing particle source on layer '{layer.Id}'.");
        }

        // The caller restores the authoritative timeline after publishing all
        // instances, so no per-instance track synchronization is needed here.
        _instances.AddRange(instances);
        _instanceIndex.Invalidate();
    }

    internal bool RemoveInstance(DrawingObjectInstanceDefinition instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var removed = _instances.Remove(instance);
        if (removed)
        {
            _instanceIndex.Invalidate();
            SynchronizeTimelineTracks();
        }
        return removed;
    }

    internal bool CanMoveInstancesInLayer(IReadOnlyCollection<string> instanceIds, int direction)
    {
        return _instanceIndex.CreateMovePlan(instanceIds, direction).Count > 0;
    }

    internal bool MoveInstancesInLayer(IReadOnlyCollection<string> instanceIds, int direction)
    {
        var plan = _instanceIndex.CreateMovePlan(instanceIds, direction);
        if (plan.Count == 0) return false;
        foreach (var (index, instance) in plan) _instances[index] = instance;
        _instanceIndex.Invalidate();
        return true;
    }

    internal void InsertInstanceStateFrames(string layerId, int frame, int count)
    {
        foreach (var instance in InstancesInLayer(layerId)) instance.InsertStateFrames(frame, count);
    }

    internal void RemoveInstanceStateFrames(string layerId, int frame, int count)
    {
        foreach (var instance in InstancesInLayer(layerId)) instance.RemoveStateFrames(frame, count);
    }

    internal void RemoveInstanceStateKeyframes(string layerId, int frame)
    {
        foreach (var instance in InstancesInLayer(layerId)) instance.RemoveStateKeyframe(frame);
    }

    private Dictionary<string, SceneLayerDefinition> NormalizeLayers()
    {
        var validLayers = new Dictionary<string, SceneLayerDefinition>(_layers.Count, StringComparer.Ordinal);
        for (var index = _layers.Count - 1; index >= 0; index--)
        {
            var layer = _layers[index];
            if (string.IsNullOrWhiteSpace(layer.Id) || !validLayers.TryAdd(layer.Id, layer)) _layers.RemoveAt(index);
        }

        if (_layers.Count == 0)
        {
            var layer = new SceneLayerDefinition { Name = "Layer 0001" };
            _layers.Add(layer);
            validLayers.Add(layer.Id, layer);
        }
        var precedingFolders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in _layers)
        {
            if (!Enum.IsDefined(layer.Kind)) layer.Kind = SceneLayerKind.Content;
            if (!precedingFolders.Contains(layer.ParentLayerId)) layer.ParentLayerId = "";
            if (layer.Kind == SceneLayerKind.Folder) precedingFolders.Add(layer.Id);
            if (layer.Kind == SceneLayerKind.Mask)
            {
                layer.MaskLayerId = "";
                layer.MaskScene ??= CreateMaskScene(FrameCount);
            }
            else
            {
                layer.MaskScene = null;
                layer.MaskLayerId = layer.Kind == SceneLayerKind.Content ? layer.MaskLayerId ?? "" : "";
            }
        }

        if (!_layers.Any(layer => layer.Kind == SceneLayerKind.Content))
        {
            _layers[0].Kind = SceneLayerKind.Content;
            _layers[0].MaskLayerId = "";
            _layers[0].MaskScene = null;
        }

        var maskIds = _layers
            .Where(layer => layer.Kind == SceneLayerKind.Mask)
            .Select(layer => layer.Id)
            .ToHashSet(StringComparer.Ordinal);
        var claimedMasks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in _layers.Where(layer => layer.Kind == SceneLayerKind.Content))
        {
            if (string.IsNullOrWhiteSpace(layer.MaskLayerId)
                || !maskIds.Contains(layer.MaskLayerId)
                || validLayers[layer.MaskLayerId].ParentLayerId != layer.ParentLayerId
                || !claimedMasks.Add(layer.MaskLayerId))
            {
                layer.MaskLayerId = "";
            }
        }

        var reassignedInstance = false;
        foreach (var instance in _instances)
        {
            var assignedLayer = validLayers.GetValueOrDefault(instance.SceneLayerId ?? "");
            if (assignedLayer?.Kind == SceneLayerKind.Content) continue;

            if (assignedLayer?.Kind == SceneLayerKind.Mask)
            {
                instance.SceneLayerId = ResolveContentLayerId(assignedLayer.Id);
                reassignedInstance = true;
                continue;
            }

            // Legacy scene tracks were keyed by instance ID. Preserve those keys
            // by promoting each unassigned instance to a distinct scene layer.
            if (!validLayers.TryGetValue(instance.Id, out var legacyLayer))
            {
                legacyLayer = new SceneLayerDefinition
                {
                    Id = instance.Id,
                    Name = $"Layer {_layers.Count + 1:0000}"
                };
                _layers.Add(legacyLayer);
                validLayers.Add(legacyLayer.Id, legacyLayer);
            }
            instance.SceneLayerId = legacyLayer.Id;
            reassignedInstance = true;
        }

        if (reassignedInstance) _instanceIndex.Invalidate();

        if (ActiveLayerId is null || !validLayers.ContainsKey(ActiveLayerId)) ActiveLayerId = _layers[0].Id;
        DrawingScene.SynchronizeSceneLayers(_layers, ActiveLayerId);
        return validLayers;
    }

    private bool HasDirectDrawingContent(string layerId, int frame)
    {
        var layer = Array.IndexOf(DrawingScene.LayerIds, layerId);
        if (layer < 0) return false;
        var sourceFrame = frame < 0 ? -1 : _timeline.EvaluateTargetExposure(layerId, frame).SourceKeyframeFrame;
        if (frame >= 0 && DrawingScene.TryGetIndexedCelCount(layer, sourceFrame, out var count)) return count > 0;
        for (var index = 0; index < DrawingScene.ObjectCount; index++)
        {
            if (DrawingScene.ObjectLayer[index] == layer
                && (frame < 0 || DrawingScene.ObjectKeyframeFrame[index] == sourceFrame)) return true;
        }
        return false;
    }

    private string ResolveContentLayerId(string? requestedLayerId)
    {
        var requested = FindLayer(requestedLayerId ?? "");
        if (requested?.Kind == SceneLayerKind.Content) return requested.Id;
        if (requested?.Kind == SceneLayerKind.Mask && GetMaskContentLayer(requested.Id) is { } linkedContent)
        {
            return linkedContent.Id;
        }

        var requestedIndex = requested is null ? -1 : _layers.IndexOf(requested);
        var active = FindLayer(ActiveLayerId);
        if (active?.Kind == SceneLayerKind.Content) return active.Id;
        if (active?.Kind == SceneLayerKind.Mask && GetMaskContentLayer(active.Id) is { } activeContent)
        {
            return activeContent.Id;
        }

        return _layers
            .Select((layer, index) => (layer, index))
            .Where(item => item.layer.Kind == SceneLayerKind.Content)
            .MinBy(item => requestedIndex < 0 ? item.index : Math.Abs(item.index - requestedIndex))
            .layer.Id;
    }

    private bool MaskSceneHasContent(string maskLayerId, int frame)
        => MaskSceneHasContent(FindMaskScene(maskLayerId), frame);

    private static bool MaskSceneHasContent(VectorScene? maskScene, int frame)
    {
        if (maskScene is null || frame < 0 || frame >= maskScene.FrameCount) return false;
        for (var objectIndex = 0; objectIndex < maskScene.ObjectCount; objectIndex++)
        {
            if (maskScene.IsObjectActive(objectIndex, frame)) return true;
        }
        return false;
    }

    private bool ApplyMaskTimelineMutation(
        string maskLayerId,
        Func<VectorScene, AnimationTimelineTrack, (bool Success, bool Changed)> mutation)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        SynchronizeTimelineTracks();
        var maskScene = FindMaskScene(maskLayerId);
        var outerTrack = _timeline.FindTrackByTargetId(maskLayerId);
        if (maskScene is null || outerTrack is null || maskScene.LayerCount <= 0) return false;

        var outerSnapshot = _timeline.CreateSnapshot();
        var maskSnapshot = maskScene.CreateSnapshot();
        try
        {
            (bool Success, bool Changed) result;
            using (_timeline.BeginBatchUpdate())
            using (maskScene.Timeline.BeginBatchUpdate())
            {
                result = mutation(maskScene, outerTrack);
            }

            if (result.Success) return result.Changed;
        }
        catch
        {
            _timeline.RestoreSnapshot(outerSnapshot);
            maskScene.RestoreSnapshot(maskSnapshot);
            throw;
        }

        _timeline.RestoreSnapshot(outerSnapshot);
        maskScene.RestoreSnapshot(maskSnapshot);
        return false;
    }

    private bool SetMaskTrackKeyframeKind(
        AnimationTimelineTrack outerTrack,
        int frame,
        TimelineKeyframeKind kind)
    {
        return kind == TimelineKeyframeKind.Populated
            ? _timeline.InsertKeyframe(outerTrack.Id, frame)
            : _timeline.InsertBlankKeyframe(outerTrack.Id, frame);
    }

    private static VectorScene CreateMaskScene(int frameCount)
    {
        var scene = new VectorScene();
        scene.CreateEmpty(frameCount: Math.Max(1, frameCount));
        scene.LayerNames[0] = "Mask";
        return scene;
    }

    private static VectorScene? RestoreMaskScene(SceneLayerKind kind, VectorSceneSnapshot? snapshot)
    {
        if (kind != SceneLayerKind.Mask) return null;
        var scene = CreateMaskScene(AnimationTimeline.DefaultDuration);
        if (snapshot is not null) scene.RestoreSnapshot(snapshot);
        return scene;
    }

    private void SynchronizeMaskSceneDurations(int frameCount)
    {
        frameCount = Math.Max(1, frameCount);
        foreach (var layer in _layers)
        {
            if (layer.Kind != SceneLayerKind.Mask) continue;
            var maskScene = layer.MaskScene ??= CreateMaskScene(frameCount);
            maskScene.SynchronizeTimelineTracks();
            using var batchUpdate = maskScene.Timeline.BeginBatchUpdate();
            foreach (var track in maskScene.Timeline.Tracks)
            {
                maskScene.Timeline.SetTrackDuration(track.Id, frameCount);
            }
            maskScene.EditFrame = Math.Clamp(maskScene.EditFrame, 0, frameCount - 1);
        }
    }

    private void MarkLightingChanged()
    {
        unchecked
        {
            LightingRevision++;
        }
    }

    private static Color DefaultLayerColor(int index)
    {
        var colors = new[]
        {
            Color.FromArgb(79, 195, 247),
            Color.FromArgb(255, 183, 77),
            Color.FromArgb(129, 199, 132),
            Color.FromArgb(244, 143, 177),
            Color.FromArgb(179, 157, 219),
            Color.FromArgb(128, 203, 196),
            Color.FromArgb(255, 138, 128),
            Color.FromArgb(255, 241, 118)
        };
        return colors[Math.Abs(index) % colors.Length];
    }
}
