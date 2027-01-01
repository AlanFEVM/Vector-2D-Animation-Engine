using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

namespace VectorAnimationEngine;

internal readonly record struct SceneCompositionObjectOwner(
    string InstanceId,
    string DrawingObjectId,
    string RootInstanceId = "")
{
    public string SceneLayerId { get; init; } = "";
}

internal readonly record struct SceneCompositionObjectPose(
    Matrix4x4 FlatToScene,
    Vector3 ExtrusionVector = default,
    float FlatStrokeScale = 1f)
{
    public static SceneCompositionObjectPose Identity { get; } = new(Matrix4x4.Identity);
}

internal readonly record struct SceneCompositionBuildMetrics(
    double BucketMilliseconds,
    double SetupMilliseconds,
    double AppendMilliseconds,
    double FinalizeMilliseconds);

internal sealed class SceneCompositionResult
{
    private readonly IReadOnlyList<SceneCompositionObjectOwner> _owners;
    private readonly IReadOnlyList<SceneCompositionObjectPose> _poses;
    private readonly IReadOnlyList<SpatialOpticalMaterial> _materials;
    private IReadOnlyDictionary<int, SceneCompositionObjectOwner>? _ownerView;

    public SceneCompositionResult(
        IReadOnlyList<SceneCompositionObjectOwner>? owners = null,
        IReadOnlyList<SceneCompositionObjectPose>? poses = null,
        IReadOnlyList<SpatialOpticalMaterial>? materials = null)
    {
        _owners = owners ?? [];
        _poses = poses ?? Enumerable.Repeat(SceneCompositionObjectPose.Identity, _owners.Count).ToArray();
        _materials = materials ?? Enumerable.Repeat(SpatialOpticalMaterial.Default, _owners.Count).ToArray();
        if (_poses.Count != _owners.Count || _materials.Count != _owners.Count)
        {
            throw new ArgumentException("Composition metadata must align with composition owners.");
        }
    }

    public static SceneCompositionResult Empty { get; } = new();
    public IReadOnlyDictionary<int, SceneCompositionObjectOwner> ObjectOwners => _ownerView ??= new IndexedOwnerMap(_owners);
    public IReadOnlyList<SceneCompositionObjectPose> ObjectPoses => _poses;
    public IReadOnlyList<SpatialOpticalMaterial> ObjectMaterials => _materials;
    internal SceneCompositionObjectPose[] CopyPoses() => _poses.ToArray();
    internal IReadOnlyList<(int Layer, int Start, int Count)> LayerObjectRanges { get; set; } = [];
    internal IReadOnlyDictionary<int, CompositeBitmap> CompositeBitmaps { get; set; } = new Dictionary<int, CompositeBitmap>();
    internal VectorScene? CompositeScene { get; init; }
    internal (long Geometry, long Active, long Summary) CompositeRevisions { get; set; }
    // The builder owns its packed arrays. Override lists and composite ranges
    // can change independently and must still be inspected on each binding.
    internal bool OwnsPackedPoses { private get; init; }
    private bool? _hasSpatialPoses;
    internal bool HasSpatialPoses
    {
        get
        {
            if (CompositeScene is not null)
                return LayerObjectRanges.Any(range => _poses[range.Start].FlatToScene != Matrix4x4.Identity);
            if (!OwnsPackedPoses || _poses is not SceneCompositionObjectPose[] poses)
                return _poses.Any(pose => pose.FlatToScene != Matrix4x4.Identity);
            if (_hasSpatialPoses is { } known) return known;
            foreach (ref readonly var pose in poses.AsSpan())
            {
                if (pose.FlatToScene == Matrix4x4.Identity) continue;
                _hasSpatialPoses = true;
                return true;
            }
            _hasSpatialPoses = false;
            return false;
        }
    }
    public IReadOnlyDictionary<int, (int Start, int Count)> HostLayerRanges { get; internal set; }
        = new Dictionary<int, (int Start, int Count)>();
    public SceneCompositionMaskPlan LayerMasks { get; internal set; } = SceneCompositionMaskPlan.Empty;
    internal IReadOnlyDictionary<string, int> InstanceAppearanceLayers { get; set; }
        = new Dictionary<string, int>(StringComparer.Ordinal);

    internal SceneCompositionResult WithPoseOverrides(IReadOnlyDictionary<int, SceneCompositionObjectPose> overrides) =>
        WithPoses(new PoseOverrides(_poses, overrides));

    private sealed class PoseOverrides(IReadOnlyList<SceneCompositionObjectPose> source,
        IReadOnlyDictionary<int, SceneCompositionObjectPose> changes) : IReadOnlyList<SceneCompositionObjectPose>
    {
        public int Count => source.Count;
        public SceneCompositionObjectPose this[int index] => changes.TryGetValue(index, out var pose) ? pose : source[index];
        public IEnumerator<SceneCompositionObjectPose> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal SceneCompositionResult WithPoses(IReadOnlyList<SceneCompositionObjectPose> poses) => new(_owners, poses, _materials)
    {
        LayerObjectRanges = LayerObjectRanges,
        HostLayerRanges = HostLayerRanges,
        LayerMasks = LayerMasks,
        InstanceAppearanceLayers = InstanceAppearanceLayers
    };

    public bool TryGetOwner(int objectIndex, out SceneCompositionObjectOwner owner)
    {
        if ((uint)objectIndex < _owners.Count)
        {
            owner = _owners[objectIndex];
            return true;
        }

        owner = default;
        return false;
    }

    public bool TryGetPose(int objectIndex, out SceneCompositionObjectPose pose)
    {
        if ((uint)objectIndex < _poses.Count)
        {
            pose = _poses[objectIndex];
            return true;
        }

        pose = default;
        return false;
    }

    public bool TryGetMaterial(int objectIndex, out SpatialOpticalMaterial material)
    {
        if ((uint)objectIndex < _materials.Count)
        {
            material = _materials[objectIndex];
            return true;
        }

        material = SpatialOpticalMaterial.Default;
        return false;
    }

    private sealed class IndexedOwnerMap(IReadOnlyList<SceneCompositionObjectOwner> owners) : IReadOnlyDictionary<int, SceneCompositionObjectOwner>
    {
        public int Count => owners.Count;
        public IEnumerable<int> Keys => Enumerable.Range(0, owners.Count);
        public IEnumerable<SceneCompositionObjectOwner> Values => owners;
        public SceneCompositionObjectOwner this[int key] => (uint)key < owners.Count ? owners[key] : throw new KeyNotFoundException();

        public bool ContainsKey(int key) => (uint)key < owners.Count;

        public bool TryGetValue(int key, out SceneCompositionObjectOwner value)
        {
            if ((uint)key < owners.Count)
            {
                value = owners[key];
                return true;
            }

            value = default;
            return false;
        }

        public IEnumerator<KeyValuePair<int, SceneCompositionObjectOwner>> GetEnumerator()
        {
            for (var index = 0; index < owners.Count; index++) yield return new KeyValuePair<int, SceneCompositionObjectOwner>(index, owners[index]);
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

internal static partial class SceneCompositionBuilder
{
    private const int PreparedChunkSize = 2048;

    public static SceneCompositionBuildMetrics LastBuildMetrics { get; private set; }
    internal static int LastActiveObjectBucketCacheHits { get; private set; }
    internal static int LastActiveObjectBucketCacheMisses { get; private set; }

    private static readonly ConditionalWeakTable<VectorScene, ActiveObjectBucketCache> ActiveObjectBucketCaches = new();

    private readonly record struct CompositionLayer(
        VectorScene Source,
        int SourceLayer,
        int SourceFrame,
        string Name,
        Matrix3x2 Transform,
        Matrix4x4 SpatialTransform,
        bool SpatialIsPlanar,
        Vector3 ExtrusionVector,
        float InheritedOpacity,
        float Alpha,
        int TintArgb,
        SpatialOpticalMaterial OpticalMaterial,
        LayerBlendMode BlendMode,
        bool Outline,
        int OutlineColorArgb,
        SceneCompositionObjectOwner Owner,
        bool SyntheticGroup = false,
        string GroupId = "",
        string ParentGroupId = "",
        bool PreserveSourceParent = false,
        DistortWarp[]? Distortions = null)
    {
        public bool IsCollisionTerrain { get; init; }
        public SymbolFilters Filters { get; init; }
        public bool IsInstanceAppearanceGroup { get; init; }
        public bool SuppressSourceOpacity { get; init; }
        // A library instance ID is reused whenever its containing symbol is placed
        // again. Layer references must resolve inside this traversal occurrence.
        public string OccurrenceId { get; init; } = "";
        public CompositionLayerGroupKey SourceGroup => new(Source,
            OccurrenceId.Length > 0 ? OccurrenceId : Owner.InstanceId);
        public IReadOnlyList<CompositionMaskKey> InheritedMasks { get; init; } = [];
        public IReadOnlyList<CompositionMaskKey> MaskContainers { get; init; } = [];
    }

    private readonly record struct SourceFrameKey(VectorScene Source, int Frame);

    private readonly record struct CompositionLayerGroupKey(VectorScene Source, string OccurrenceId);

    private readonly record struct CompositionWorkItem(
        VectorScene Source,
        int SourceObject,
        int DestinationLayer,
        Matrix3x2 Transform,
        SceneCompositionObjectPose Pose,
        float Alpha,
        int TintArgb,
        SpatialOpticalMaterial OpticalMaterial,
        SceneCompositionObjectOwner Owner,
        DistortWarp[]? Distortions = null);

    private enum PreparedCompositionKind : byte
    {
        Primitive,
        Path,
        Freehand,
        MixingStroke,
        Curve,
        ImportedSvg,
        Bitmap,
        Text
    }

    private readonly record struct PreparedCompositionObject(
        PreparedCompositionKind Kind,
        int DestinationLayer,
        ShapeKind Shape,
        PointF Center,
        SizeF Size,
        float Angle,
        float Stroke,
        int FillArgb,
        int StrokeArgb,
        uint Atoms,
        PointF Start,
        PointF Control,
        PointF End,
        PointF[] Points,
        PointF[][] Contours,
        LineEndpointStyle StartEndpointStyle = LineEndpointStyle.Round,
        LineEndpointStyle EndEndpointStyle = LineEndpointStyle.Round)
    {
        public SvgNativeStrokeStyle? SvgStrokeStyle { get; init; }
        public bool UseSourceLocalPathGeometry { get; init; }
        public bool LinearGradientEnabled { get; init; }
        public GradientKind GradientKind { get; init; }
        public int GradientStartArgb { get; init; }
        public int GradientEndArgb { get; init; }
        public PointF GradientStart { get; init; }
        public PointF GradientEnd { get; init; }
        public GradientStop[] GradientStops { get; init; } = [];
        public PointF[] GradientPath { get; init; } = [];
        public MixingBrushTrajectorySample[] MixingSamples { get; init; } = [];
        public MixingBrushRegionData? MixingRegion { get; init; }
        public PointF[][] ShapeGradientMappingContours { get; init; } = [];
        public PathBezierNode[][] PathBezierContours { get; init; } = [];
        public PathBezierNode[] FreehandBezierNodes { get; init; } = [];
        public VectorScene.PreparedCurve? Curve { get; init; }
        public VectorScene.CompositionCurveCache.Copy? CachedCurve { get; init; }
        public int ShapeVertexCount { get; init; }
        public PointF Control2 { get; init; }
        public string ImportedSvgSource { get; init; } = "";
        public string ImportedSvgName { get; init; } = "";
        public string ImportedSvgAssetId { get; init; } = "";
        public BitmapObjectData? BitmapObjectData { get; init; }
        public TextObjectData? TextObjectData { get; init; }
        public bool FillAutoMergeProtected { get; init; }
        public bool QuadraticLineEditing { get; init; }
        public DistortWarp[] Distortions { get; init; } = [];
    }

    public static SceneCompositionResult Build(
        VectorScene destination,
        SceneDefinition? sceneDefinition,
        IReadOnlyList<DrawingObjectDefinition> drawingObjects,
        int frame,
        decimal parentFps = 30m,
        bool includeDirectDrawing = true,
        bool compositeWithHostLayers = false,
        IReadOnlySet<string>? sceneLayerFilter = null,
        DrawingObjectInstanceDefinition? onlyRoot = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drawingObjects);

        if (sceneDefinition is null)
        {
            destination.CreateEmpty();
            return SceneCompositionResult.Empty;
        }

        var definitionsById = DefinitionsById(drawingObjects);
        var layers = new List<CompositionLayer>();
        var hostLayerRanges = new Dictionary<int, (int Start, int Count)>();
        var timeline = sceneDefinition.Timeline;
        var localFrame = Math.Clamp(frame, 0, Math.Max(0, sceneDefinition.FrameCount - 1));
        var drawing = sceneDefinition.DrawingScene;
        var directLayers = new bool[drawing.LayerCount];
        if (includeDirectDrawing)
        {
            var frames = new int[drawing.LayerCount];
            drawing.PopulateActiveKeyframeFrames(localFrame, frames);
            for (var layer = 0; layer < frames.Length; layer++)
            {
                if (frames[layer] == int.MinValue) continue;
                foreach (var index in drawing.GetCelObjectIndices(layer, frames[layer]))
                {
                    if (drawing.ObjectHidden[index]) continue;
                    directLayers[layer] = true;
                    break;
                }
            }
        }
        foreach (var sceneLayer in sceneDefinition.Layers)
        {
            if (onlyRoot is not null && onlyRoot.SceneLayerId != sceneLayer.Id) continue;
            if (sceneLayerFilter is not null && !sceneLayerFilter.Contains(sceneLayer.Id)) continue;
            if (sceneLayer.Kind == SceneLayerKind.Folder || !sceneDefinition.IsLayerVisible(sceneLayer)
                || !timeline.EvaluateTargetExposure(sceneLayer.Id, localFrame).HasContent)
            {
                continue;
            }

            var hostLayer = Array.IndexOf(sceneDefinition.DrawingScene.LayerIds, sceneLayer.Id);
            var outlined = sceneLayer.Outline || (sceneLayer.ParentLayerId.Length > 0
                && sceneDefinition.DrawingScene.IsLayerEffectivelyOutlined(hostLayer));
            var firstLayer = layers.Count;
            foreach (var instance in sceneDefinition.InstancesInLayer(sceneLayer.Id))
            {
                if (onlyRoot is not null && !ReferenceEquals(instance, onlyRoot)) continue;
                var state = instance.EvaluateState(localFrame);
                if (instance.EditorHidden || !state.Visible
                    || !definitionsById.TryGetValue(instance.DrawingObjectId, out var drawingObject))
                {
                    continue;
                }

                var spatialTransform = InstanceSpatialMatrix(drawingObject, state);
                CollectDrawingObjectLayers(
                    drawingObject,
                    instance,
                    InstanceMatrix(drawingObject, state),
                    spatialTransform,
                    InstanceSpatialIsPlanar(state),
                    CreateRootExtrusionVector(state, spatialTransform),
                    localFrame,
                    parentFps,
                    definitionsById,
                    layers,
                    new HashSet<string>(StringComparer.Ordinal),
                    $"{instance.Name} / {sceneLayer.Name}",
                    instance.Id,
                    inheritedOutline: outlined,
                    inheritedOutlineColorArgb: sceneLayer.ColorArgb);
            }

            if (sceneLayer.Kind == SceneLayerKind.Content && (uint)hostLayer < directLayers.Length && directLayers[hostLayer])
            {
                layers.Add(new CompositionLayer(
                    sceneDefinition.DrawingScene, hostLayer, localFrame, sceneLayer.Name,
                    Matrix3x2.Identity, Matrix4x4.Identity, true, Vector3.Zero,
                    1f, 1f, Color.White.ToArgb(), SpatialOpticalMaterial.Default,
                    LayerBlendMode.Normal, outlined, sceneLayer.ColorArgb,
                    new SceneCompositionObjectOwner("", sceneDefinition.Id) { SceneLayerId = sceneLayer.Id })
                {
                    Filters = sceneDefinition.DrawingScene.GetLayerSymbolFilters(hostLayer)
                });
            }
            if (!compositeWithHostLayers && sceneLayer.BlendMode != LayerBlendMode.Normal && layers.Count > firstLayer)
            {
                WrapCompositionRangeInGroup(
                    layers,
                    firstLayer,
                    sceneLayer.Name,
                    sceneLayer.BlendMode,
                    outlined,
                    sceneLayer.ColorArgb);
            }
            if (hostLayer >= 0 && layers.Count > firstLayer)
                hostLayerRanges[hostLayer] = (firstLayer, layers.Count - firstLayer);
        }

        var result = BuildLayers(destination, layers, Math.Max(AnimationTimeline.DefaultDuration, sceneDefinition.FrameCount));
        result.HostLayerRanges = hostLayerRanges;
        return result;
    }

    public static SceneCompositionResult BuildDrawingObjectChildren(
        VectorScene destination,
        DrawingObjectDefinition? drawingObject,
        IReadOnlyList<DrawingObjectDefinition> drawingObjects,
        int frame,
        decimal parentFps = 30m,
        bool compositeWithHostLayers = false)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drawingObjects);
        if (drawingObject is null || drawingObject.Instances.Count == 0)
        {
            destination.CreateEmpty();
            return SceneCompositionResult.Empty;
        }

        return BuildDrawingObjectChildrenCore(destination, drawingObject, drawingObjects, frame, parentFps,
            hostLayerFilter: null, compositeWithHostLayers: compositeWithHostLayers);
    }

    public static SceneCompositionResult BuildDrawingObjectInstanceForBreakApart(
        VectorScene destination,
        ICompositionDefinition? container,
        DrawingObjectInstanceDefinition? instance,
        IReadOnlyList<DrawingObjectDefinition> drawingObjects,
        int frame,
        decimal parentFps = 30m)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drawingObjects);
        if (container is null || instance is null)
        {
            destination.CreateEmpty();
            return SceneCompositionResult.Empty;
        }

        var containerScene = container switch
        {
            DrawingObjectDefinition drawing => drawing.Scene,
            SceneDefinition scene => scene.DrawingScene,
            _ => throw new InvalidOperationException("The symbol container has no drawing surface.")
        };
        var localFrame = Math.Clamp(frame, 0, Math.Max(0, container.FrameCount - 1));
        var definitionsById = DefinitionsById(drawingObjects);
        if (!instance.EvaluateState(localFrame).Visible
            || !container.Timeline.EvaluateTargetExposure(instance.SceneLayerId, localFrame).HasContent
            || !definitionsById.TryGetValue(instance.DrawingObjectId, out var child))
        {
            destination.CreateEmpty();
            return SceneCompositionResult.Empty;
        }

        var layers = new List<CompositionLayer>();
        var hostLayer = Array.IndexOf(containerScene.LayerIds, instance.SceneLayerId);
        var hostOutline = hostLayer >= 0 && containerScene.IsLayerEffectivelyOutlined(hostLayer);
        if (hostLayer >= 0
            && hostLayer < containerScene.LayerBlendModes.Length
            && containerScene.LayerBlendModes[hostLayer] != LayerBlendMode.Normal)
        {
            throw new InvalidDataException("Break Apart cannot flatten a symbol instance from a blended host layer.");
        }
        var instanceState = instance.EvaluateState(localFrame);
        var spatialTransform = InstanceSpatialMatrix(child, instanceState);
        CollectDrawingObjectLayers(
            child,
            instance,
            InstanceMatrix(child, instanceState),
            spatialTransform,
            InstanceSpatialIsPlanar(instanceState),
            CreateRootExtrusionVector(instanceState, spatialTransform),
            localFrame,
            parentFps,
            definitionsById,
            layers,
            new HashSet<string>(StringComparer.Ordinal) { container.Id },
            instance.Name,
            instance.Id,
            inheritedOpacity: 1f,
            synchronize: false,
            inheritedOutline: hostOutline,
            inheritedOutlineColorArgb: hostOutline ? containerScene.LayerColorArgb[hostLayer] : 0,
            bakeAppearanceGroups: true);
        if (layers.Any(layer => layer.Source.HasLayerEffects || layer.Filters.HasEnabled
            || layer.BlendMode != LayerBlendMode.Normal))
        {
            throw new InvalidDataException("Break Apart cannot flatten symbols that use folders, masks, blend modes, or filters.");
        }

        var vectorizedSources = new Dictionary<SourceFrameKey, VectorScene>();
        var materializedLayers = new CompositionLayer[layers.Count];
        for (var index = 0; index < layers.Count; index++)
        {
            var layer = layers[index];
            var key = new SourceFrameKey(layer.Source, layer.SourceFrame);
            if (!vectorizedSources.TryGetValue(key, out var vectorized))
            {
                var activeObjects = BuildActiveObjectsByLayer(layer.Source, layer.SourceFrame);
                var importedObjects = Enumerable.Range(0, layer.Source.LayerCount)
                    .Where(layerIndex => layer.Source.IsLayerEffectivelyVisible(layerIndex))
                    .SelectMany(layerIndex => activeObjects[layerIndex])
                    .Where(objectIndex => layer.Source.ShapeKind[objectIndex] == ShapeKind.ImportedSvg)
                    .ToArray();
                if (importedObjects.Length == 0)
                {
                    vectorized = layer.Source;
                }
                else
                {
                    vectorized = new VectorScene();
                    vectorized.RestoreSnapshot(layer.Source.CreateSnapshot());
                    vectorized.EditFrame = layer.SourceFrame;
                    vectorized.BreakApartImportedSvgObjects(importedObjects, createDrawingLayers: false);
                }
                vectorizedSources.Add(key, vectorized);
            }

            materializedLayers[index] = new CompositionLayer(
                vectorized,
                layer.SourceLayer,
                layer.SourceFrame,
                layer.Name,
                layer.Transform,
                layer.SpatialTransform,
                layer.SpatialIsPlanar,
                layer.ExtrusionVector,
                layer.InheritedOpacity,
                layer.Alpha,
                layer.TintArgb,
                layer.OpticalMaterial,
                layer.BlendMode,
                layer.Outline,
                layer.OutlineColorArgb,
                layer.Owner,
                layer.SyntheticGroup,
                layer.GroupId,
                layer.ParentGroupId,
                layer.PreserveSourceParent,
                layer.Distortions)
            {
                IsCollisionTerrain = layer.IsCollisionTerrain,
                OccurrenceId = layer.OccurrenceId,
                InheritedMasks = layer.InheritedMasks,
                MaskContainers = layer.MaskContainers
            };
        }

        return BuildLayers(destination, materializedLayers, Math.Max(AnimationTimeline.DefaultDuration, container.FrameCount));
    }

    public static SceneCompositionMaskPlan BuildDrawingObjectOnionSkin(
        VectorScene destination,
        DrawingObjectDefinition? drawingObject,
        IReadOnlyList<DrawingObjectDefinition> drawingObjects,
        int frame,
        decimal parentFps = 30m,
        bool includeLocalArtwork = false)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drawingObjects);
        if (drawingObject is null || !includeLocalArtwork && drawingObject.Instances.Count == 0)
        {
            destination.CreateEmpty();
            return SceneCompositionMaskPlan.Empty;
        }

        drawingObject.SynchronizeTimelineTracks();
        var scene = drawingObject.Scene;
        if (!scene.HasOnionSkinPreviewEnabled)
        {
            destination.CreateEmpty();
            return SceneCompositionMaskPlan.Empty;
        }

        var currentFrame = Math.Clamp(frame, 0, Math.Max(0, drawingObject.FrameCount - 1));
        var candidates = new List<(int Layer, int Frame, float Opacity, bool IsPrevious)>();
        var seen = new HashSet<(int Layer, int Keyframe)>();
        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            if (!scene.IsLayerEligibleForOnionSkin(layer)) continue;
            var track = scene.Timeline.FindTrackByTargetId(scene.LayerIds[layer]);
            if (track is null) continue;
            var currentExposure = track.EvaluateExposure(Math.Min(currentFrame, track.Duration - 1));
            var currentKeyframe = currentExposure.HasContent ? currentExposure.SourceKeyframeFrame : -1;
            for (var offset = scene.OnionSkinPreviousFrames; offset >= 1; offset--)
            {
                var previewFrame = currentFrame - offset;
                if (previewFrame < 0) continue;
                AddCandidate(previewFrame, offset, isPrevious: true);
            }
            for (var offset = 1; offset <= scene.OnionSkinNextFrames; offset++)
            {
                var previewFrame = currentFrame + offset;
                if (previewFrame >= track.Duration) continue;
                AddCandidate(previewFrame, offset, isPrevious: false);
            }

            void AddCandidate(int previewFrame, int offset, bool isPrevious)
            {
                var exposure = track.EvaluateExposure(previewFrame);
                if (!exposure.HasContent
                    || exposure.SourceKeyframeFrame == currentKeyframe
                    || !seen.Add((layer, exposure.SourceKeyframeFrame)))
                {
                    return;
                }
                candidates.Add((layer, previewFrame, 0.18f + 0.32f / offset, isPrevious));
            }
        }

        var definitionsById = DefinitionsById(drawingObjects);
        var previews = new List<(VectorScene Scene, float Opacity, bool? IsPrevious)>(candidates.Count);
        var maskSources = new List<(VectorScene Scene, SceneCompositionMaskPlan Plan)>();
        foreach (var candidate in candidates)
        {
            if (!includeLocalArtwork && !drawingObject.InstancesInLayer(scene.LayerIds[candidate.Layer]).Any(instance =>
                    IsDrawingObjectInstanceActive(drawingObject, instance, candidate.Frame)
                    && definitionsById.ContainsKey(instance.DrawingObjectId)))
            {
                continue;
            }

            var preview = new VectorScene();
            var result = includeLocalArtwork
                ? BuildDrawingObjectOnionExposure(preview, drawingObject, candidate.Layer, candidate.Frame,
                    parentFps, definitionsById)
                : BuildDrawingObjectChildrenCore(
                preview,
                drawingObject,
                drawingObjects,
                candidate.Frame,
                parentFps,
                candidate.Layer,
                definitionsById,
                excludeEffectivelyLockedLayers: true);
            if (preview.ObjectCount > 0)
            {
                previews.Add((preview, candidate.Opacity, candidate.IsPrevious));
                maskSources.Add((preview, result.LayerMasks));
            }
        }
        destination.CombineOnionSkinPreviews(previews);
        return CombineOnionSkinMaskPlans(maskSources);
    }

    /// <summary>
    /// Builds the onion-skin preview for a scene composition. Every requested
    /// neighbouring frame is composed through <see cref="Build"/> and tinted by
    /// <see cref="VectorScene.CombineOnionSkinPreviews"/>. Neighbouring frames
    /// that resolve to the same layer exposures as the current frame are skipped
    /// so a held Cel is not drawn twice.
    /// </summary>
    public static SceneCompositionMaskPlan BuildSceneOnionSkin(
        VectorScene destination,
        SceneDefinition? sceneDefinition,
        IReadOnlyList<DrawingObjectDefinition> drawingObjects,
        int frame,
        decimal parentFps = 30m)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drawingObjects);
        if (sceneDefinition is null || !sceneDefinition.HasOnionSkinPreviewEnabled)
        {
            destination.CreateEmpty();
            return SceneCompositionMaskPlan.Empty;
        }

        sceneDefinition.SynchronizeTimelineTracks();
        var timeline = sceneDefinition.Timeline;
        var lastFrame = Math.Max(0, sceneDefinition.FrameCount - 1);
        var currentFrame = Math.Clamp(frame, 0, lastFrame);
        var previews = new List<(VectorScene Scene, float Opacity, bool? IsPrevious)>();
        var maskSources = new List<(VectorScene Scene, SceneCompositionMaskPlan Plan)>();
        var seenExposures = new HashSet<(string LayerId, int SourceFrame)>();
        for (var offset = sceneDefinition.OnionSkinPreviousFrames; offset >= 1; offset--)
        {
            AddPreview(currentFrame - offset, offset, isPrevious: true);
        }

        for (var offset = 1; offset <= sceneDefinition.OnionSkinNextFrames; offset++)
        {
            AddPreview(currentFrame + offset, offset, isPrevious: false);
        }

        destination.CombineOnionSkinPreviews(previews);
        return CombineOnionSkinMaskPlans(maskSources);

        void AddPreview(int previewFrame, int offset, bool isPrevious)
        {
            if (previewFrame < 0 || previewFrame > lastFrame) return;
            var changedLayers = sceneDefinition.Layers.Where(layer =>
            {
                if (layer.Kind != SceneLayerKind.Content) return false;
                var current = timeline.EvaluateTargetExposure(layer.Id, currentFrame);
                var neighbour = timeline.EvaluateTargetExposure(layer.Id, previewFrame);
                return neighbour.HasContent && (!current.HasContent
                    || current.SourceKeyframeFrame != neighbour.SourceKeyframeFrame)
                    && seenExposures.Add((layer.Id, neighbour.SourceKeyframeFrame));
            }).Select(layer => layer.Id).ToHashSet(StringComparer.Ordinal);
            if (changedLayers.Count == 0) return;
            var preview = new VectorScene();
            var result = Build(preview, sceneDefinition, drawingObjects, previewFrame, parentFps, sceneLayerFilter: changedLayers);
            if (preview.ObjectCount == 0) return;
            previews.Add((preview, 0.18f + 0.32f / offset, isPrevious));
            maskSources.Add((preview, result.LayerMasks));
        }
    }

    private static SceneCompositionResult BuildDrawingObjectChildrenCore(
        VectorScene destination,
        DrawingObjectDefinition? drawingObject,
        IReadOnlyList<DrawingObjectDefinition> drawingObjects,
        int frame,
        decimal parentFps,
        int? hostLayerFilter,
        IReadOnlyDictionary<string, DrawingObjectDefinition>? definitionsById = null,
        bool excludeEffectivelyLockedLayers = false,
        bool compositeWithHostLayers = false)
    {
        if (drawingObject is null || drawingObject.Instances.Count == 0)
        {
            destination.CreateEmpty();
            return SceneCompositionResult.Empty;
        }

        definitionsById ??= DefinitionsById(drawingObjects);
        var layers = new List<CompositionLayer>();
        var hostLayerRanges = new Dictionary<int, (int Start, int Count)>();
        drawingObject.SynchronizeTimelineTracks();
        var localFrame = Math.Clamp(frame, 0, Math.Max(0, drawingObject.FrameCount - 1));
        var ancestry = new HashSet<string>(StringComparer.Ordinal) { drawingObject.Id };
        for (var hostLayer = 0; hostLayer < drawingObject.Scene.LayerCount; hostLayer++)
        {
            if (hostLayerFilter is not null && hostLayer != hostLayerFilter.Value) continue;
            if (excludeEffectivelyLockedLayers
                && drawingObject.Scene.IsLayerEffectivelyLocked(hostLayer))
            {
                continue;
            }
            var hostOutline = drawingObject.Scene.IsLayerEffectivelyOutlined(hostLayer);
            var firstLayer = layers.Count;
            foreach (var instance in drawingObject.InstancesInLayer(drawingObject.Scene.LayerIds[hostLayer]))
            {
                if (!IsDrawingObjectInstanceActive(drawingObject, instance, localFrame)
                    || !definitionsById.TryGetValue(instance.DrawingObjectId, out var child))
                {
                    continue;
                }

                var instanceState = instance.EvaluateState(localFrame);
                var spatialTransform = InstanceSpatialMatrix(child, instanceState);
                CollectDrawingObjectLayers(
                    child,
                    instance,
                    InstanceMatrix(child, instanceState),
                    spatialTransform,
                    InstanceSpatialIsPlanar(instanceState),
                    CreateRootExtrusionVector(instanceState, spatialTransform),
                    localFrame,
                    parentFps,
                    definitionsById,
                    layers,
                    ancestry,
                    instance.Name,
                    instance.Id,
                    inheritedOutline: hostOutline,
                    inheritedOutlineColorArgb: hostOutline
                        ? drawingObject.Scene.LayerColorArgb[hostLayer]
                        : 0,
                    excludeEffectivelyLockedLayers: excludeEffectivelyLockedLayers);
            }

            if (!compositeWithHostLayers && hostLayer < drawingObject.Scene.LayerBlendModes.Length
                && drawingObject.Scene.LayerBlendModes[hostLayer] != LayerBlendMode.Normal
                && layers.Count > firstLayer)
            {
                WrapCompositionRangeInGroup(
                    layers,
                    firstLayer,
                    drawingObject.Scene.LayerNames[hostLayer],
                    drawingObject.Scene.LayerBlendModes[hostLayer],
                    hostOutline,
                    drawingObject.Scene.LayerColorArgb[hostLayer]);
            }
            if (layers.Count > firstLayer) hostLayerRanges[hostLayer] = (firstLayer, layers.Count - firstLayer);
        }

        var result = BuildLayers(destination, layers, Math.Max(AnimationTimeline.DefaultDuration, drawingObject.FrameCount));
        result.HostLayerRanges = hostLayerRanges;
        return result;
    }

    public static SceneCompositionResult BuildDrawingObjectPreview(
        VectorScene destination,
        DrawingObjectDefinition? drawingObject,
        IReadOnlyList<DrawingObjectDefinition> drawingObjects,
        PointF position,
        int frame,
        float opacity = 0.48f,
        decimal parentFps = 30m)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(drawingObjects);
        if (drawingObject is null || !drawingObjects.Any(item => string.Equals(item.Id, drawingObject.Id, StringComparison.Ordinal)))
        {
            destination.CreateEmpty();
            return SceneCompositionResult.Empty;
        }

        var definitionsById = DefinitionsById(drawingObjects);
        var previewInstance = new DrawingObjectInstanceDefinition
        {
            Id = $"drag-preview-{drawingObject.Id}",
            DrawingObjectId = drawingObject.Id,
            Name = drawingObject.Name,
            X = position.X,
            Y = position.Y
        };
        var layers = new List<CompositionLayer>();
        var localFrame = Math.Clamp(frame, 0, Math.Max(0, drawingObject.FrameCount - 1));
        var previewState = previewInstance.EvaluateState(localFrame);
        var spatialTransform = InstanceSpatialMatrix(drawingObject, previewState);
        CollectDrawingObjectLayers(
            drawingObject,
            previewInstance,
            InstanceMatrix(drawingObject, previewState),
            spatialTransform,
            InstanceSpatialIsPlanar(previewState),
            CreateRootExtrusionVector(previewState, spatialTransform),
            localFrame,
            parentFps,
            definitionsById,
            layers,
            new HashSet<string>(StringComparer.Ordinal),
            drawingObject.Name,
            previewInstance.Id);
        var result = BuildLayers(destination, layers, Math.Max(AnimationTimeline.DefaultDuration, drawingObject.FrameCount));
        destination.ApplyOpacity(opacity);
        return result;
    }

    private static Dictionary<string, DrawingObjectDefinition> DefinitionsById(IReadOnlyList<DrawingObjectDefinition> drawingObjects)
    {
        return drawingObjects
            .Where(item => !string.IsNullOrWhiteSpace(item.Id))
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
    }

    private static void CollectDrawingObjectLayers(
        DrawingObjectDefinition drawingObject,
        DrawingObjectInstanceDefinition instance,
        Matrix3x2 transform,
        Matrix4x4 spatialTransform,
        bool spatialIsPlanar,
        Vector3 extrusionVector,
        int parentFrame,
        decimal parentFps,
        IReadOnlyDictionary<string, DrawingObjectDefinition> definitionsById,
        List<CompositionLayer> layers,
        ISet<string> ancestry,
        string path,
        string rootInstanceId,
        float inheritedOpacity = 1f,
        float inheritedAlpha = 1f,
        int inheritedTintArgb = unchecked((int)0xffffffff),
        SpatialOpticalMaterial? inheritedOpticalMaterial = null,
        bool synchronize = true,
        bool inheritedOutline = false,
        int inheritedOutlineColorArgb = 0,
        string inheritedParentGroupId = "",
        bool excludeEffectivelyLockedLayers = false,
        IReadOnlyList<DistortWarp>? inheritedDistortions = null,
        bool bakeAppearanceGroups = false,
        IReadOnlyList<CompositionMaskKey>? inheritedMasks = null,
        IReadOnlyList<CompositionMaskKey>? maskContainers = null,
        IReadOnlySet<int>? sourceLayerFilter = null)
    {
        if (!ancestry.Add(drawingObject.Id)) return;
        try
        {
            var source = drawingObject.Scene;
            var occurrenceId = Guid.NewGuid().ToString("N");
            if (synchronize)
            {
                source.SynchronizeTimelineTracks();
                drawingObject.SynchronizeTimelineTracks();
            }
            var state = instance.EvaluateState(parentFrame);
            var compositionDistortions = ComposeInstanceDistortions(
                state.Distortion,
                transform,
                inheritedDistortions);
            var alpha = Math.Clamp(inheritedAlpha * state.Alpha, 0f, 1f);
            var tintArgb = MultiplyTintArgb(inheritedTintArgb, state.TintArgb);
            var opticalMaterial = instance.OpticalMaterialOverride
                ?? inheritedOpticalMaterial
                ?? SpatialOpticalMaterial.Default;
            var localFrame = DrawingObjectInstanceDefinition.ResolvePlaybackFrame(
                parentFrame,
                parentFps,
                drawingObject.FrameCount,
                state);
            // A child blend operates against the symbol's own transparent group,
            // then the symbol as a whole blends against its parent's backdrop.
            var isolateAppearance = state.Filters.HasEnabled || state.BlendMode != LayerBlendMode.Normal
                || !bakeAppearanceGroups && state.Alpha != 1f
                || drawingObject.Instances.Any(child => IsDrawingObjectInstanceActive(drawingObject, child, localFrame)
                    && child.EvaluateState(localFrame).BlendMode != LayerBlendMode.Normal);
            if (isolateAppearance && source.LayerCount > 0)
            {
                var filterGroupId = Guid.NewGuid().ToString("N");
                layers.Add(new CompositionLayer(
                    source, 0, localFrame, $"{path} / Appearance", transform, spatialTransform,
                    spatialIsPlanar, extrusionVector, state.Alpha, 1f, unchecked((int)0xffffffff),
                    SpatialOpticalMaterial.Default, state.BlendMode == LayerBlendMode.Normal ? LayerBlendMode.Isolate : state.BlendMode, inheritedOutline,
                    inheritedOutlineColorArgb,
                    new SceneCompositionObjectOwner(instance.Id, drawingObject.Id, rootInstanceId),
                    SyntheticGroup: true, GroupId: filterGroupId, ParentGroupId: inheritedParentGroupId)
                {
                    Filters = state.Filters,
                    IsInstanceAppearanceGroup = true,
                    OccurrenceId = occurrenceId,
                    InheritedMasks = inheritedMasks ?? [],
                    MaskContainers = maskContainers ?? []
                });
                inheritedParentGroupId = filterGroupId;
                alpha = inheritedAlpha; // Apply this instance's opacity once to the completed group.
            }
            for (var sourceLayer = 0; sourceLayer < source.LayerCount; sourceLayer++)
            {
                if (sourceLayerFilter is not null && !sourceLayerFilter.Contains(sourceLayer)) continue;
                // Locked mask roots and their nested artwork are dependencies
                // of otherwise eligible onion content, not visible previews.
                if (excludeEffectivelyLockedLayers && source.IsLayerEffectivelyLocked(sourceLayer)
                    && source.GetLayerKind(sourceLayer) != DrawingLayerKind.Mask
                    && maskContainers is not { Count: > 0 }) continue;
                var layerMasks = inheritedMasks ?? [];
                if (source.TryGetMaskLayerIndex(sourceLayer, out var sourceMask))
                    layerMasks = AppendMaskKey(layerMasks, new(source, occurrenceId, source.LayerIds[sourceMask]));
                var childMaskContainers = maskContainers ?? [];
                if (source.GetLayerKind(sourceLayer) == DrawingLayerKind.Mask)
                    childMaskContainers = AppendMaskKey(childMaskContainers, new(source, occurrenceId, source.LayerIds[sourceLayer]));
                var outline = inheritedOutline || source.IsLayerEffectivelyOutlined(sourceLayer);
                var outlineColorArgb = inheritedOutline
                    ? inheritedOutlineColorArgb
                    : source.LayerColorArgb[sourceLayer];
                var blendMode = sourceLayer < source.LayerBlendModes.Length
                    ? source.LayerBlendModes[sourceLayer]
                    : LayerBlendMode.Normal;
                if (blendMode == LayerBlendMode.Normal && source.GetLayerKind(sourceLayer) == DrawingLayerKind.Folder
                    && drawingObject.Instances.Any(child =>
                        IsDrawingObjectInstanceActive(drawingObject, child, localFrame)
                        && child.EvaluateState(localFrame).BlendMode != LayerBlendMode.Normal
                        && source.IsLayerDescendantOf(Array.IndexOf(source.LayerIds, child.SceneLayerId), sourceLayer)))
                {
                    // Keep the folder's existing GDI isolation semantics in spatial batching too.
                    blendMode = LayerBlendMode.Isolate;
                }
                var activeChildren = drawingObject.InstancesInLayer(source.LayerIds[sourceLayer])
                    .Where(childInstance => IsDrawingObjectInstanceActive(drawingObject, childInstance, localFrame))
                    .Select(childInstance => definitionsById.TryGetValue(childInstance.DrawingObjectId, out var child)
                        ? (Instance: childInstance, DrawingObject: child)
                        : default)
                    .Where(item => item.Instance is not null && item.DrawingObject is not null)
                    .ToArray();
                var sourceParentGroupId = string.IsNullOrWhiteSpace(source.LayerParentIds[sourceLayer])
                    ? inheritedParentGroupId
                    : "";
                var hostGroupId = "";
                if (activeChildren.Length > 0 && (blendMode != LayerBlendMode.Normal
                    || sourceParentGroupId.Length == 0 && !string.IsNullOrWhiteSpace(source.LayerParentIds[sourceLayer])
                    || !bakeAppearanceGroups
                    && (source.LayerOpacity[sourceLayer] != 1f || inheritedOpacity != 1f)))
                {
                    hostGroupId = Guid.NewGuid().ToString("N");
                    layers.Add(new CompositionLayer(
                        source,
                        sourceLayer,
                        localFrame,
                        $"{path} / {source.LayerNames[sourceLayer]} group",
                        transform,
                        spatialTransform,
                        spatialIsPlanar,
                        extrusionVector,
                        Math.Clamp(source.LayerOpacity[sourceLayer] * inheritedOpacity, 0f, 1f),
                        1f,
                        unchecked((int)0xffffffff),
                        SpatialOpticalMaterial.Default,
                        blendMode == LayerBlendMode.Normal && source.LayerOpacity[sourceLayer] * inheritedOpacity != 1f
                            ? LayerBlendMode.Isolate : blendMode,
                        outline,
                        outlineColorArgb,
                        new SceneCompositionObjectOwner(instance.Id, drawingObject.Id, rootInstanceId),
                        SyntheticGroup: true,
                        GroupId: hostGroupId,
                        ParentGroupId: sourceParentGroupId,
                        PreserveSourceParent: true,
                        Distortions: compositionDistortions)
                    {
                        OccurrenceId = occurrenceId,
                        InheritedMasks = layerMasks,
                        MaskContainers = maskContainers ?? []
                    });
                }

                var localLayer = new CompositionLayer(
                    source,
                    sourceLayer,
                    localFrame,
                    $"{path} / {source.LayerNames[sourceLayer]}",
                    transform,
                    spatialTransform,
                    spatialIsPlanar,
                    extrusionVector,
                    hostGroupId.Length > 0 ? 1f : inheritedOpacity,
                    alpha,
                    tintArgb,
                    opticalMaterial,
                    hostGroupId.Length > 0 ? LayerBlendMode.Normal : blendMode,
                    outline,
                    outlineColorArgb,
                    new SceneCompositionObjectOwner(instance.Id, drawingObject.Id, rootInstanceId),
                    ParentGroupId: hostGroupId.Length > 0 ? hostGroupId : sourceParentGroupId,
                    Distortions: compositionDistortions)
                {
                    IsCollisionTerrain = source.IsCollisionTerrainLayer(sourceLayer),
                    Filters = source.HasSymbolFilters && drawingObject.Timeline
                        .EvaluateTargetExposure(source.LayerIds[sourceLayer], localFrame).HasContent
                        ? source.GetLayerSymbolFilters(sourceLayer) : default,
                    SuppressSourceOpacity = hostGroupId.Length > 0,
                    OccurrenceId = occurrenceId,
                    InheritedMasks = layerMasks,
                    MaskContainers = maskContainers ?? []
                };
                foreach (var childItem in activeChildren)
                {
                    var childInstance = childItem.Instance!;
                    var child = childItem.DrawingObject!;
                    var childTransform = InstanceMatrix(child, childInstance, localFrame) * transform;
                    var childSpatialIsPlanar = spatialIsPlanar && InstanceSpatialIsPlanar(childInstance, localFrame);
                    var childSpatialTransform = childSpatialIsPlanar
                        ? Lift(childTransform)
                        : InstanceSpatialMatrix(child, childInstance, localFrame) * spatialTransform;

                    CollectDrawingObjectLayers(
                        child,
                        childInstance,
                        childTransform,
                        childSpatialTransform,
                        childSpatialIsPlanar,
                        extrusionVector,
                        localFrame,
                        state.PlaybackFps,
                        definitionsById,
                        layers,
                        ancestry,
                        $"{path} / {childInstance.Name}",
                        rootInstanceId,
                        hostGroupId.Length > 0 ? 1f : inheritedOpacity * Math.Clamp(source.LayerOpacity[sourceLayer], 0f, 1f),
                        alpha,
                        tintArgb,
                        opticalMaterial,
                        synchronize,
                        outline,
                        outlineColorArgb,
                        hostGroupId.Length > 0 ? hostGroupId
                            : sourceParentGroupId.Length > 0 ? sourceParentGroupId : inheritedParentGroupId,
                        excludeEffectivelyLockedLayers,
                        compositionDistortions,
                        bakeAppearanceGroups,
                        layerMasks,
                        childMaskContainers);
                }
                // Composition layers are stored front to back. Instances on a host
                // layer therefore precede its local drawing in the flattened stack.
                layers.Add(localLayer);
            }
        }
        finally
        {
            ancestry.Remove(drawingObject.Id);
        }
    }

    private static DistortWarp[] ComposeInstanceDistortions(
        DistortWarp? localDistortion,
        Matrix3x2 transform,
        IReadOnlyList<DistortWarp>? inheritedDistortions)
    {
        var inheritedCount = inheritedDistortions?.Count ?? 0;
        var hasLocal = localDistortion is { IsValid: true };
        if (!hasLocal && inheritedCount == 0) return [];

        var result = new DistortWarp[inheritedCount + (hasLocal ? 1 : 0)];
        var offset = 0;
        if (hasLocal)
        {
            result[0] = localDistortion!.Value.AffineTransform(transform);
            offset = 1;
        }
        for (var index = 0; index < inheritedCount; index++)
        {
            result[offset + index] = inheritedDistortions![index].DeepClone();
        }
        return result;
    }

    private static DistortWarp[] PrepareCompositionDistortions(in CompositionWorkItem workItem)
    {
        workItem.Source.TryGetObjectDistortions(workItem.SourceObject, out var objectDistortions);
        var inheritedCount = workItem.Distortions?.Length ?? 0;
        if (objectDistortions.Length == 0 && inheritedCount == 0) return [];

        var result = new DistortWarp[objectDistortions.Length + inheritedCount];
        for (var index = 0; index < objectDistortions.Length; index++)
        {
            result[index] = workItem.Transform.IsIdentity
                ? objectDistortions[index].DeepClone()
                : objectDistortions[index].AffineTransform(workItem.Transform);
        }
        for (var index = 0; index < inheritedCount; index++)
        {
            result[objectDistortions.Length + index] = workItem.Distortions![index].DeepClone();
        }
        return result;
    }

    private static void WrapCompositionRangeInGroup(
        List<CompositionLayer> layers,
        int firstLayer,
        string name,
        LayerBlendMode blendMode,
        bool outline,
        int outlineColorArgb)
    {
        if ((uint)firstLayer >= layers.Count) return;
        var groupId = Guid.NewGuid().ToString("N");
        var template = layers[firstLayer];
        layers.Insert(firstLayer, template with
        {
            Name = name,
            InheritedOpacity = 1f,
            Alpha = 1f,
            TintArgb = unchecked((int)0xffffffff),
            OpticalMaterial = SpatialOpticalMaterial.Default,
            BlendMode = blendMode,
            Outline = outline,
            OutlineColorArgb = outlineColorArgb,
            SyntheticGroup = true,
            GroupId = groupId,
            ParentGroupId = "",
            PreserveSourceParent = false,
            Filters = default,
            IsCollisionTerrain = false
        });

        for (var index = firstLayer + 1; index < layers.Count; index++)
        {
            var layer = layers[index];
            if (!string.IsNullOrWhiteSpace(layer.ParentGroupId)) continue;
            if (!layer.SyntheticGroup
                && layer.SourceLayer < layer.Source.LayerParentIds.Length
                && !string.IsNullOrWhiteSpace(layer.Source.LayerParentIds[layer.SourceLayer]))
            {
                continue;
            }

            layers[index] = layer with { ParentGroupId = groupId };
        }
    }

    private static bool IsDrawingObjectInstanceActive(
        DrawingObjectDefinition drawingObject,
        DrawingObjectInstanceDefinition instance,
        int frame)
    {
        if (instance.EditorHidden || !instance.EvaluateState(frame).Visible) return false;
        var scene = drawingObject.Scene;
        var layer = Array.IndexOf(scene.LayerIds, instance.SceneLayerId);
        return layer >= 0
            && scene.IsLayerEffectivelyVisible(layer)
            && drawingObject.Timeline.EvaluateTargetExposure(instance.SceneLayerId, frame).HasContent;
    }

    private static SceneCompositionResult BuildLayers(
        VectorScene destination,
        IReadOnlyList<CompositionLayer> layers,
        int duration)
    {
        var phaseStarted = Stopwatch.GetTimestamp();
        LastActiveObjectBucketCacheHits = 0;
        LastActiveObjectBucketCacheMisses = 0;
        var sourceObjectsByLayer = BuildSourceObjectBuckets(layers);
        var expectedObjectCount = 0;
        var populatedDestinationLayers = new List<int>(layers.Count);
        for (var destinationLayer = 0; destinationLayer < layers.Count; destinationLayer++)
        {
            var layer = layers[destinationLayer];
            var sourceObjectCount = SourceObjects(layer, sourceObjectsByLayer).Length;
            expectedObjectCount += sourceObjectCount;
            if (sourceObjectCount > 0) populatedDestinationLayers.Add(destinationLayer);
        }
        var bucketMilliseconds = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;

        phaseStarted = Stopwatch.GetTimestamp();
        destination.CreateEmpty(Math.Max(1, layers.Count));
        destination.EditFrame = 0;
        using (destination.Timeline.BeginBatchUpdate())
        {
            destination.SynchronizeTimelineTracks();
            foreach (var track in destination.Timeline.Tracks)
            {
                destination.Timeline.SetTrackDuration(track.Id, Math.Max(1, duration));
            }
        }

        var destinationLayerBySource = new Dictionary<CompositionLayerGroupKey, Dictionary<string, int>>();
        var destinationLayerByGroupId = new Dictionary<string, int>(StringComparer.Ordinal);
        var instanceAppearanceLayers = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var destinationLayer = 0; destinationLayer < layers.Count; destinationLayer++)
        {
            var layer = layers[destinationLayer];
            destination.LayerNames[destinationLayer] = layer.IsCollisionTerrain
                ? VectorScene.CollisionTerrainLayerName
                : layer.Name;
            destination.LayerKinds[destinationLayer] = layer.SyntheticGroup
                ? DrawingLayerKind.Folder
                : layer.Source.GetLayerKind(layer.SourceLayer);
            destination.LayerLocked[destinationLayer] = !layer.SyntheticGroup
                && layer.Source.LayerLocked[layer.SourceLayer];
            destination.LayerVisible[destinationLayer] = layer.SyntheticGroup
                || layer.Source.LayerVisible[layer.SourceLayer];
            destination.LayerOpacity[destinationLayer] = layer.SyntheticGroup
                ? Math.Clamp(layer.InheritedOpacity, 0f, 1f)
                : layer.SuppressSourceOpacity ? 1f
                : Math.Clamp(layer.Source.LayerOpacity[layer.SourceLayer] * layer.InheritedOpacity, 0f, 1f);
            destination.LayerBlendModes[destinationLayer] = layer.BlendMode;
            destination.SetLayerSymbolFilters(destinationLayer, layer.Filters);
            if (layer.IsInstanceAppearanceGroup && layer.Owner.InstanceId == layer.Owner.RootInstanceId)
                instanceAppearanceLayers.Add(layer.Owner.InstanceId, destinationLayer);
            destination.LayerOutline[destinationLayer] = layer.Outline;
            destination.LayerColorArgb[destinationLayer] = layer.Outline
                ? layer.OutlineColorArgb
                : layer.Source.LayerColorArgb[layer.SourceLayer];
            if (!string.IsNullOrWhiteSpace(layer.GroupId))
            {
                destinationLayerByGroupId.Add(layer.GroupId, destinationLayer);
            }
            if (layer.SyntheticGroup) continue;

            var groupKey = layer.SourceGroup;
            if (!destinationLayerBySource.TryGetValue(groupKey, out var map))
            {
                map = new Dictionary<string, int>(StringComparer.Ordinal);
                destinationLayerBySource.Add(groupKey, map);
            }

            map[layer.Source.LayerIds[layer.SourceLayer]] = destinationLayer;
        }

        for (var destinationLayer = 0; destinationLayer < layers.Count; destinationLayer++)
        {
            var layer = layers[destinationLayer];
            if (!string.IsNullOrWhiteSpace(layer.ParentGroupId)
                && destinationLayerByGroupId.TryGetValue(layer.ParentGroupId, out var explicitParentLayer))
            {
                destination.LayerParentIds[destinationLayer] = destination.LayerIds[explicitParentLayer];
            }

            if (layer.SyntheticGroup)
            {
                if (string.IsNullOrWhiteSpace(destination.LayerParentIds[destinationLayer])
                    && layer.PreserveSourceParent
                    && destinationLayerBySource.TryGetValue(
                        layer.SourceGroup,
                        out var syntheticMap)
                    && layer.SourceLayer < layer.Source.LayerParentIds.Length
                    && syntheticMap.TryGetValue(layer.Source.LayerParentIds[layer.SourceLayer], out var syntheticParentLayer))
                {
                    destination.LayerParentIds[destinationLayer] = destination.LayerIds[syntheticParentLayer];
                }
                continue;
            }
            var map = destinationLayerBySource[layer.SourceGroup];
            var sourceLayer = layer.SourceLayer;
            if (string.IsNullOrWhiteSpace(destination.LayerParentIds[destinationLayer])
                && sourceLayer < layer.Source.LayerParentIds.Length
                && map.TryGetValue(layer.Source.LayerParentIds[sourceLayer], out var parentLayer))
            {
                destination.LayerParentIds[destinationLayer] = destination.LayerIds[parentLayer];
            }

            if (sourceLayer < layer.Source.LayerMaskIds.Length
                && map.TryGetValue(layer.Source.LayerMaskIds[sourceLayer], out var maskLayer))
            {
                destination.LayerMaskIds[destinationLayer] = destination.LayerIds[maskLayer];
            }
        }
        var setupMilliseconds = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;

        phaseStarted = Stopwatch.GetTimestamp();
        CompositionMetadata? metadata = null;
        SceneCompositionResult? composite = null;
        destination.BeginCompositionBounds(expectedObjectCount);
        destination.BeginDeferredAppend(expectedObjectCount, populatedDestinationLayers);
        try
        {
            var packedBatch = expectedObjectCount >= 8192 && CanUsePackedBatch(layers, sourceObjectsByLayer);
            if (!packedBatch && expectedObjectCount >= CompositeBitmap.MinimumCount)
                composite = TryAppendCompositeBitmaps(destination, layers, sourceObjectsByLayer);
            if (packedBatch)
            {
                var workItems = BuildWorkItems(layers, sourceObjectsByLayer, expectedObjectCount);
                var packedObjects = new PackedSceneObject[workItems.Length];
                metadata = new CompositionMetadata(workItems.Length, packed: true);
                ParallelBatch.For(workItems.Length, 4096, (_, start, end) =>
                {
                    for (var index = start; index < end; index++)
                    {
                        ref readonly var workItem = ref workItems[index];
                        packedObjects[index] = PreparePackedObject(workItem);
                        metadata.Write(index, workItem);
                    }
                });

                var firstObject = destination.AppendPackedObjects(packedObjects);
                if (firstObject != 0
                    || firstObject + packedObjects.Length != destination.ObjectCount)
                {
                    throw new InvalidOperationException("Packed composition metadata lost object-index alignment.");
                }
            }
            else if (composite is null)
            {
                metadata = new CompositionMetadata(expectedObjectCount, packed: false);
                var parallel = expectedObjectCount >= 8192 || HasDenseCurves(layers, sourceObjectsByLayer, expectedObjectCount);
                var capacity = parallel ? Math.Min(PreparedChunkSize, expectedObjectCount) : 0;
                // Keep only the active chunk of transforms and preparation results.
                // The packed path above needs its entire array for a single upload.
                CompositionWorkItem[] work = parallel ? new CompositionWorkItem[capacity] : [];
                PreparedCompositionObject[] prepared = parallel ? new PreparedCompositionObject[capacity] : [];
                int pending = 0;
                for (var destinationLayer = 0; destinationLayer < layers.Count; destinationLayer++)
                {
                    var layer = layers[destinationLayer];
                    var pose = CreateObjectPose(layer.Transform, layer.SpatialTransform, layer.SpatialIsPlanar, layer.ExtrusionVector);
                    foreach (var sourceObject in SourceObjects(layer, sourceObjectsByLayer))
                    {
                        var item = new CompositionWorkItem(layer.Source, sourceObject, destinationLayer,
                            layer.Transform, pose, layer.Alpha, layer.TintArgb, layer.OpticalMaterial,
                            layer.Owner, layer.Distortions);
                        if (parallel)
                        {
                            work[pending++] = item;
                            if (pending == capacity)
                            {
                                AppendPreparedChunk(destination, work, prepared, pending, metadata);
                                pending = 0;
                            }
                            continue;
                        }
                        var destinationObject = AppendPreparedObject(destination, PrepareObject(item));
                        if (destinationObject >= 0) metadata.Append(destinationObject, item);
                    }
                }
                if (pending > 0) AppendPreparedChunk(destination, work, prepared, pending, metadata);
            }
        }
        finally
        {
            destination.EndDeferredAppend();
        }
        var appendMilliseconds = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;

        phaseStarted = Stopwatch.GetTimestamp();
        destination.CompleteDeferredBuild();
        destination.FinishCompositionBounds();
        var result = composite ?? metadata!.Complete(destination.ObjectCount);
        var maskPlan = BuildLayerMaskPlan(layers);
        var finalizeMilliseconds = Stopwatch.GetElapsedTime(phaseStarted).TotalMilliseconds;
        LastBuildMetrics = new SceneCompositionBuildMetrics(
            bucketMilliseconds,
            setupMilliseconds,
            appendMilliseconds,
            finalizeMilliseconds);
        if (composite is not null)
            result.CompositeRevisions = (destination.GeometryRevision, destination.ActiveContentRevision, destination.SummaryRevision);
        if (composite is null && destination.ObjectCount > 0)
        {
            var ranges = new List<(int, int, int)>(layers.Count);
            for (var first = 0; first < destination.ObjectCount;)
            {
                var layer = destination.ObjectLayer[first];
                var end = first + 1;
                while (end < destination.ObjectCount && destination.ObjectLayer[end] == layer) end++;
                ranges.Add((layer, first, end - first));
                first = end;
            }
            result.LayerObjectRanges = ranges;
        }
        result.LayerMasks = maskPlan;
        result.InstanceAppearanceLayers = instanceAppearanceLayers;
        return result;
    }

    // Imported sheets often contain only hundreds of paths, each with
    // thousands of points. Count the exposed paths, not the entire symbol.
    private static bool HasDenseCurves(IReadOnlyList<CompositionLayer> layers,
        IReadOnlyDictionary<SourceFrameKey, int[][]> buckets, int count)
    {
        if (count < 64 || ParallelBatch.MaximumWorkerCount == 1) return false;
        long atoms = 0;
        int curves = 0;
        foreach (var layer in layers)
        {
            var source = layer.Source;
            foreach (var index in SourceObjects(layer, buckets))
            {
                if (source.ShapeKind[index] is not (ShapeKind.Path or ShapeKind.Freeform)) continue;
                atoms += source.AtomCount[index];
                curves++;
                if (atoms >= 100_000 || curves >= PreparedChunkSize) return true;
            }
        }
        return false;
    }

    private static void AppendPreparedChunk(
        VectorScene destination,
        CompositionWorkItem[] workItems,
        PreparedCompositionObject[] preparedObjects,
        int count,
        CompositionMetadata metadata)
    {
        var first = destination.ObjectCount;
        // Legacy strokes can populate a shared dictionary when read.
        // Materialize these, and non-vector payloads, on the owner thread.
        for (var index = 0; index < count; index++)
        {
            ref readonly var work = ref workItems[index];
            var kind = work.Source.ShapeKind[work.SourceObject];
            if (kind == ShapeKind.Path || kind == ShapeKind.Freeform
                && work.Source.TryGetStoredFreehandNodes(work.SourceObject, out _)) continue;
            preparedObjects[index] = PrepareObject(work);
        }
        int batchSize = count < PreparedChunkSize ? 32 : 256;
        // Equal object counts can hide very different numbers of cubic
        // segments. Let idle workers take another range, keeping every
        // result at its source index and all scene mutations below.
        var options = new ParallelOptions { MaxDegreeOfParallelism = ParallelBatch.WorkerCount(count, batchSize) };
        Parallel.For(0, count, options, index =>
        {
            var item = preparedObjects[index];
            ref readonly var work = ref workItems[index];
            if (item.Points is null) item = PrepareObject(work, destination.CompositionCurves, first + index);
            var path = item.PathBezierContours.Length > 0;
            if (!item.UseSourceLocalPathGeometry && (path || item.FreehandBezierNodes.Length >= 2))
            {
                var curve = path
                    ? VectorScene.PrepareComposedPath(item.PathBezierContours)
                    : VectorScene.PrepareComposedStroke(item.FreehandBezierNodes);
                if (curve is not null && destination.CompositionCurves is not null)
                    curve.Input = VectorScene.CompositionCurveCache.ReadSource(work.Source, work.SourceObject, work.Transform);
                item = item with { Curve = curve };
            }
            else if (item.Kind == PreparedCompositionKind.Path && !item.UseSourceLocalPathGeometry
                && item.CachedCurve is null && item.Contours.Length > 0)
            {
                var polygon = VectorScene.PreparePathContours(item.Contours);
                item = item with { Center = polygon.Center, Size = polygon.Size, Contours = polygon.Local,
                    UseSourceLocalPathGeometry = true, ShapeVertexCount = 0 };
            }
            preparedObjects[index] = item;
        });

        for (var index = 0; index < count; index++)
        {
            var destinationObject = AppendPreparedObject(destination, preparedObjects[index]);
            if (destinationObject >= 0) metadata.Append(destinationObject, workItems[index]);
        }
        Array.Clear(preparedObjects, 0, count);
    }

    // Packed workers own disjoint indices. Editable paths are appended in
    // order and can collapse, so only that case needs a shorter result.
    private sealed class CompositionMetadata(int capacity, bool packed)
    {
        private readonly SceneCompositionObjectOwner[] _owners = new SceneCompositionObjectOwner[capacity];
        private readonly SceneCompositionObjectPose[] _poses = new SceneCompositionObjectPose[capacity];
        private readonly SpatialOpticalMaterial[] _materials = new SpatialOpticalMaterial[capacity];
        private int _count = packed ? capacity : 0;

        public void Write(int index, in CompositionWorkItem item)
        {
            _owners[index] = item.Owner;
            _poses[index] = item.Pose;
            _materials[index] = item.OpticalMaterial;
        }

        public void Append(int index, in CompositionWorkItem item)
        {
            if (index != _count) throw new InvalidOperationException("Composition metadata lost object-index alignment.");
            Write(index, item);
            _count++;
        }

        public SceneCompositionResult Complete(int count)
        {
            if (count != _count) throw new InvalidOperationException("Composition metadata does not align with destination objects.");
            return new SceneCompositionResult(Used(_owners), Used(_poses), Used(_materials)) { OwnsPackedPoses = true };

            T[] Used<T>(T[] items) => items.Length == count ? items : items[..count];
        }
    }

    private static bool CanUsePackedBatch(
        IReadOnlyList<CompositionLayer> layers,
        IReadOnlyDictionary<SourceFrameKey, int[][]> sourceObjectsByLayer)
    {
        foreach (var layer in layers)
        {
            if (HasShear(layer.Transform) || layer.Distortions is { Length: > 0 }) return false;
            var sourceObjects = SourceObjects(layer, sourceObjectsByLayer);
            foreach (var sourceObject in sourceObjects)
            {
                if (layer.Source.GetSvgStrokeStyle(sourceObject) is not null) return false;
                if (layer.Source.TryGetObjectDistortions(sourceObject, out _)) return false;
                if (layer.Source.ShapeKind[sourceObject] is ShapeKind.Path
                    or ShapeKind.Freeform
                    or ShapeKind.MixingStroke
                    or ShapeKind.ImportedSvg
                    or ShapeKind.Bitmap
                    or ShapeKind.Text)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static CompositionWorkItem[] BuildWorkItems(
        IReadOnlyList<CompositionLayer> layers,
        IReadOnlyDictionary<SourceFrameKey, int[][]> sourceObjectsByLayer,
        int expectedObjectCount)
    {
        var workItems = new CompositionWorkItem[expectedObjectCount];
        var index = 0;
        for (var destinationLayer = 0; destinationLayer < layers.Count; destinationLayer++)
        {
            var layer = layers[destinationLayer];
            var pose = CreateObjectPose(
                layer.Transform,
                layer.SpatialTransform,
                layer.SpatialIsPlanar,
                layer.ExtrusionVector);
            var sourceObjects = SourceObjects(layer, sourceObjectsByLayer);
            foreach (var sourceObject in sourceObjects)
            {
                workItems[index++] = new CompositionWorkItem(
                    layer.Source,
                    sourceObject,
                    destinationLayer,
                    layer.Transform,
                    pose,
                    layer.Alpha,
                    layer.TintArgb,
                    layer.OpticalMaterial,
                    layer.Owner,
                    layer.Distortions);
            }
        }

        return workItems;
    }

    private static int[] SourceObjects(
        CompositionLayer layer,
        IReadOnlyDictionary<SourceFrameKey, int[][]> sourceObjectsByLayer)
    {
        return layer.SyntheticGroup
            ? []
            : sourceObjectsByLayer[new SourceFrameKey(layer.Source, layer.SourceFrame)][layer.SourceLayer];
    }

    private static Dictionary<SourceFrameKey, int[][]> BuildSourceObjectBuckets(
        IReadOnlyList<CompositionLayer> layers)
    {
        var result = new Dictionary<SourceFrameKey, int[][]>();
        foreach (var layer in layers)
        {
            var key = new SourceFrameKey(layer.Source, layer.SourceFrame);
            if (!result.ContainsKey(key)) result[key] = BuildActiveObjectsByLayer(layer.Source, layer.SourceFrame);
        }

        return result;
    }

    private static int[][] BuildActiveObjectsByLayer(VectorScene source, int frame)
    {
        var activeKeyframes = new int[source.LayerCount];
        source.PopulateActiveKeyframeFrames(frame, activeKeyframes);
        var cache = ActiveObjectBucketCaches.GetValue(source, static _ => new ActiveObjectBucketCache());
        if (cache.TryGet(source, activeKeyframes, out var cached))
        {
            LastActiveObjectBucketCacheHits++;
            return cached;
        }

        LastActiveObjectBucketCacheMisses++;
        // Keep the sorted buckets for layers still showing the same Cel. A
        // keyframe on another layer need not enumerate every terrain object.
        var objectsByLayer = new int[source.LayerCount][];
        var sameContent = cache.MatchesContent(source);
        for (var layer = 0; layer < objectsByLayer.Length; layer++)
        {
            var keyframe = activeKeyframes[layer];
            if (sameContent && cache.GetHeldLayer(layer, keyframe) is { } held)
            {
                objectsByLayer[layer] = held;
                continue;
            }
            var objects = objectsByLayer[layer] = source.CopyVisibleCel(layer, keyframe);
            for (var i = 1; i < objects.Length; i++)
            {
                if (CompareSourceObjects(source, objects[i - 1], objects[i]) <= 0) continue;
                Array.Sort(objects, (a, b) => CompareSourceObjects(source, a, b));
                break;
            }
        }

        cache.Store(source, activeKeyframes, objectsByLayer);
        return objectsByLayer;
    }

    private sealed class ActiveObjectBucketCache
    {
        private long _geometryRevision = -1;
        private long _activeContentRevision = -1;
        private int _objectCount = -1;
        private int _layerCount = -1;
        private int[] _activeKeyframes = [];
        private int[][] _objectsByLayer = [];
        public CompositeBitmap?[] Bitmaps { get; private set; } = [];

        public bool MatchesContent(VectorScene source) => _geometryRevision == source.GeometryRevision
                && _activeContentRevision == source.ActiveContentRevision
                && _objectCount == source.ObjectCount
                && _layerCount == source.LayerCount;

        public int[]? GetHeldLayer(int layer, int frame) =>
            _activeKeyframes[layer] == frame ? _objectsByLayer[layer] : null;

        public bool TryGet(VectorScene source, int[] activeKeyframes, out int[][] objectsByLayer)
        {
            if (MatchesContent(source) && _activeKeyframes.AsSpan().SequenceEqual(activeKeyframes))
            {
                objectsByLayer = _objectsByLayer;
                return true;
            }

            objectsByLayer = [];
            return false;
        }

        public void Store(VectorScene source, int[] activeKeyframes, int[][] objectsByLayer)
        {
            if (Bitmaps.Length != source.LayerCount) Bitmaps = new CompositeBitmap?[source.LayerCount];
            _geometryRevision = source.GeometryRevision;
            _activeContentRevision = source.ActiveContentRevision;
            _objectCount = source.ObjectCount;
            _layerCount = source.LayerCount;
            _activeKeyframes = (int[])activeKeyframes.Clone();
            _objectsByLayer = objectsByLayer;
        }
    }

    private static int CompareSourceObjects(VectorScene source, int a, int b)
    {
        var comparison = source.ObjectOrder[a].CompareTo(source.ObjectOrder[b]);
        if (comparison != 0) return comparison;
        comparison = source.ObjectSubOrder[a].CompareTo(source.ObjectSubOrder[b]);
        return comparison != 0 ? comparison : a.CompareTo(b);
    }

    private static PreparedCompositionObject PrepareObject(in CompositionWorkItem workItem,
        VectorScene.CompositionCurveCache? curves = null, int slot = -1)
    {
        var source = workItem.Source;
        var sourceObject = workItem.SourceObject;
        var destinationLayer = workItem.DestinationLayer;
        var transform = workItem.Transform;
        var identityTransform = transform.IsIdentity;
        var shape = source.ShapeKind[sourceObject];
        var determinant = identityTransform ? 1f : transform.M11 * transform.M22 - transform.M12 * transform.M21;
        var stroke = source.Stroke[sourceObject] * MathF.Sqrt(Math.Abs(determinant));
        var fillArgb = ApplyInstanceAppearance(source.Argb[sourceObject], workItem.Alpha, workItem.TintArgb);
        var strokeArgb = ApplyInstanceAppearance(source.StrokeArgb[sourceObject], workItem.Alpha, workItem.TintArgb);
        var atoms = source.AtomCount[sourceObject];
        var distortions = PrepareCompositionDistortions(workItem);

        if (shape == ShapeKind.Text)
        {
            if (!source.TryGetTextObjectData(sourceObject, out var textObjectData))
            {
                throw new InvalidOperationException("Text composition source is missing its editable payload.");
            }

            if (textObjectData.ColorRanges is { } colors && (workItem.TintArgb & 0xFFFFFF) != 0xFFFFFF)
            {
                var tint = workItem.TintArgb;
                textObjectData = textObjectData with
                {
                    ColorRanges = colors.ConvertAll(range => range with
                    {
                        Rgb = ApplyInstanceAppearance(range.Rgb, 1f, tint) & 0xFFFFFF
                    })
                };
            }

            if (!TryPrepareEditableTextTransform(
                    source,
                    sourceObject,
                    transform,
                    identityTransform,
                    determinant,
                    out var textCenter,
                    out var textSize,
                    out var textAngle))
            {
                if (source.TryGetTextWorldContours(sourceObject, out var textContours)
                    && textContours.Length > 0)
                {
                    for (var contourIndex = 0; contourIndex < textContours.Length; contourIndex++)
                    {
                        var contour = textContours[contourIndex];
                        for (var pointIndex = 0; pointIndex < contour.Length; pointIndex++)
                        {
                            contour[pointIndex] = TransformPoint(contour[pointIndex], transform, identityTransform);
                        }
                    }

                    return new PreparedCompositionObject(
                        PreparedCompositionKind.Path,
                        destinationLayer,
                        ShapeKind.Path,
                        PointF.Empty,
                        SizeF.Empty,
                        0,
                        0,
                        fillArgb,
                        Color.Transparent.ToArgb(),
                        atoms,
                        PointF.Empty,
                        PointF.Empty,
                        PointF.Empty,
                        [],
                        textContours)
                    {
                        Distortions = distortions
                    };
                }
                if (!string.IsNullOrWhiteSpace(textObjectData.Content))
                {
                    throw new InvalidOperationException(
                        "Unsupported text composition transform could not be materialized to outline geometry.");
                }

                PrepareApproximateObjectTransform(
                    source,
                    sourceObject,
                    transform,
                    identityTransform,
                    out textCenter,
                    out textSize,
                    out textAngle);
            }

            return new PreparedCompositionObject(
                PreparedCompositionKind.Text,
                destinationLayer,
                ShapeKind.Text,
                textCenter,
                textSize,
                textAngle,
                0,
                fillArgb,
                Color.Transparent.ToArgb(),
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                [],
                [])
            {
                TextObjectData = textObjectData,
                Distortions = distortions
            };
        }

        if (shape == ShapeKind.ImportedSvg)
        {
            if (!source.TryGetImportedSvgSource(sourceObject, out var importedSvgSource))
            {
                throw new InvalidOperationException("Imported SVG composition source is missing its payload.");
            }
            source.TryGetImportedSvgName(sourceObject, out var importedSvgName);
            source.TryGetImportedSvgAssetId(sourceObject, out var importedSvgAssetId);

            var importedCenter = new PointF(source.X[sourceObject], source.Y[sourceObject]);
            var importedSize = new SizeF(source.Width[sourceObject], source.Height[sourceObject]);
            var importedAngle = source.Angle[sourceObject];
            if (!identityTransform)
            {
                if (TryPrepareImportedSvgTransform(
                        importedCenter,
                        importedSize,
                        importedAngle,
                        transform,
                        out var transformedCenter,
                        out var transformedSize,
                        out var transformedAngle))
                {
                    importedCenter = transformedCenter;
                    importedSize = transformedSize;
                    importedAngle = transformedAngle;
                }
                else
                {
                    var wrapped = WrapImportedSvgTransform(
                        importedSvgSource,
                        importedCenter,
                        importedSize,
                        importedAngle,
                        transform);
                    importedSvgSource = wrapped.Source;
                    importedCenter = wrapped.Center;
                    importedSize = wrapped.Size;
                    importedAngle = 0;
                }
            }
            if ((workItem.TintArgb & 0x00ffffff) != 0x00ffffff)
            {
                importedSvgSource = WrapImportedSvgTint(importedSvgSource, importedSize, workItem.TintArgb);
            }

            return new PreparedCompositionObject(
                PreparedCompositionKind.ImportedSvg,
                destinationLayer,
                shape,
                importedCenter,
                importedSize,
                importedAngle,
                0,
                fillArgb,
                strokeArgb,
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                [],
                [])
            {
                ImportedSvgSource = importedSvgSource,
                ImportedSvgName = importedSvgName,
                ImportedSvgAssetId = importedSvgAssetId,
                Distortions = distortions
            };
        }

        if (shape == ShapeKind.Bitmap)
        {
            if (!source.TryGetBitmapObjectData(sourceObject, out var bitmapObjectData))
            {
                throw new InvalidOperationException("Bitmap composition source is missing its payload.");
            }

            var bitmapCenter = new PointF(source.X[sourceObject], source.Y[sourceObject]);
            var bitmapSize = new SizeF(source.Width[sourceObject], source.Height[sourceObject]);
            var bitmapAngle = source.Angle[sourceObject];
            if (!identityTransform)
            {
                if (bitmapObjectData.UsesAlignedTileEdges && bitmapAngle == 0 && distortions is not { Length: > 0 }
                    && TryTransformTileBounds(bitmapCenter, bitmapSize, transform, out var tileCenter, out var tileSize))
                {
                    bitmapCenter = tileCenter;
                    bitmapSize = tileSize;
                }
                else if (determinant > 0 && TryPrepareImportedSvgTransform(
                        bitmapCenter,
                        bitmapSize,
                        bitmapAngle,
                        transform,
                        out var transformedCenter,
                        out var transformedSize,
                        out var transformedAngle))
                {
                    bitmapCenter = transformedCenter;
                    bitmapSize = transformedSize;
                    bitmapAngle = transformedAngle;
                }
                else
                {
                    source.TryGetObjectDistortions(sourceObject, out var sourceDistortions);
                    var bitmapTransform = transform;
                    distortions = VectorScene.TransformBitmapDistortions(
                        source.GetRawObjectWorldBounds(sourceObject),
                        sourceDistortions,
                        point => TransformPoint(point, bitmapTransform, identityTransform: false));
                    if (workItem.Distortions is { Length: > 0 } inheritedDistortions)
                    {
                        distortions = distortions.Concat(inheritedDistortions).ToArray();
                    }
                }
            }

            return new PreparedCompositionObject(
                PreparedCompositionKind.Bitmap,
                destinationLayer,
                shape,
                bitmapCenter,
                bitmapSize,
                bitmapAngle,
                0,
                fillArgb,
                strokeArgb,
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                [],
                [])
            {
                // Instance alpha and tint ride on the composed object's Argb channel, exactly
                // as they do for imported SVG, so the renderers keep one tinting rule.
                BitmapObjectData = bitmapObjectData,
                Distortions = distortions
            };
        }

        if (shape == ShapeKind.MixingStroke)
        {
            if (source.TryGetMixingBrushWorldRegion(sourceObject, out var mixingRegion))
            {
                var vertices = new MixingBrushRegionVertex[mixingRegion.Vertices.Length];
                for (var vertexIndex = 0; vertexIndex < vertices.Length; vertexIndex++)
                {
                    var vertex = mixingRegion.Vertices[vertexIndex];
                    vertices[vertexIndex] = vertex with
                    {
                        Point = TransformPoint(vertex.Point, transform, identityTransform),
                        Argb = ApplyInstanceAppearance(vertex.Argb, workItem.Alpha, workItem.TintArgb)
                    };
                }

                var transformedRegion = new MixingBrushRegionData(
                    vertices,
                    mixingRegion.TriangleIndices.ToArray());
                return new PreparedCompositionObject(
                    PreparedCompositionKind.MixingStroke,
                    destinationLayer,
                    shape,
                    PointF.Empty,
                    SizeF.Empty,
                    0,
                    0,
                    vertices[^1].Argb,
                    Color.Transparent.ToArgb(),
                    atoms,
                    PointF.Empty,
                    PointF.Empty,
                    PointF.Empty,
                    [],
                    [])
                {
                    MixingRegion = transformedRegion,
                    Distortions = distortions
                };
            }

            if (!source.TryGetMixingStrokeWorldSamples(sourceObject, out var mixingSamples))
            {
                throw new InvalidOperationException("Mixing-stroke composition source is missing its trajectory payload.");
            }

            var diameterScale = MathF.Sqrt(Math.Abs(determinant));
            for (var sampleIndex = 0; sampleIndex < mixingSamples.Length; sampleIndex++)
            {
                var sample = mixingSamples[sampleIndex];
                mixingSamples[sampleIndex] = sample with
                {
                    Point = TransformPoint(sample.Point, transform, identityTransform),
                    Diameter = Math.Max(VectorUnits.MinimumStrokeUnits, sample.Diameter * diameterScale),
                    Argb = ApplyInstanceAppearance(sample.Argb, workItem.Alpha, workItem.TintArgb)
                };
            }

            return new PreparedCompositionObject(
                PreparedCompositionKind.MixingStroke,
                destinationLayer,
                shape,
                PointF.Empty,
                SizeF.Empty,
                0,
                0,
                mixingSamples[^1].Argb,
                Color.Transparent.ToArgb(),
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                [],
                [])
            {
                MixingSamples = mixingSamples,
                Distortions = distortions
            };
        }

        if (shape == ShapeKind.Path && distortions.Length == 0
            && source.TryGetPathLocalContours(sourceObject, out var localContours)
            && (identityTransform || CanTranslateLocalPath(source, sourceObject, transform, localContours)))
        {
            var prepared = new PreparedCompositionObject(
                PreparedCompositionKind.Path,
                destinationLayer,
                shape,
                new PointF(source.X[sourceObject] + transform.M31, source.Y[sourceObject] + transform.M32),
                new SizeF(source.Width[sourceObject], source.Height[sourceObject]),
                source.Angle[sourceObject],
                stroke,
                fillArgb,
                strokeArgb,
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                [],
                localContours)
            {
                UseSourceLocalPathGeometry = true,
                Distortions = distortions
            };
            if (source.TryGetPathBezierLocalContours(sourceObject, out var localBezierContours))
            {
                prepared = prepared with { PathBezierContours = localBezierContours };
            }

            return WithGradient(
                prepared,
                source,
                sourceObject,
                transform,
                identityTransform,
                workItem.Alpha,
                workItem.TintArgb,
                preserveSourceGeometry: identityTransform);
        }

        // Check only after the authored local-path shortcut. A cache hit
        // replaces projection and sampling, never the current paint or pose.
        if (shape is ShapeKind.Path or ShapeKind.Freeform
            && curves?.PrepareLocalCopy(slot, source, sourceObject, transform, stroke) is { } copy)
        {
            var kind = copy.Open ? PreparedCompositionKind.Freehand : PreparedCompositionKind.Path;
            var prepared = new PreparedCompositionObject(kind, destinationLayer, shape, PointF.Empty,
                SizeF.Empty, 0, stroke, fillArgb, strokeArgb, atoms, PointF.Empty, PointF.Empty,
                PointF.Empty, [], []) { CachedCurve = copy, Distortions = distortions };
            return WithGradient(prepared, source, sourceObject, transform, identityTransform,
                workItem.Alpha, workItem.TintArgb);
        }

        PointF[][] contours = [];
        if (shape == ShapeKind.Path
            && (source.TryGetPathBezierWorldContours(sourceObject, out var bezierContours)
                || source.TryGetPathWorldContours(sourceObject, out contours)))
        {
            for (var contourIndex = 0; contourIndex < contours.Length; contourIndex++)
            {
                var contour = contours[contourIndex];
                for (var pointIndex = 0; pointIndex < contour.Length; pointIndex++)
                {
                    contour[pointIndex] = TransformPoint(contour[pointIndex], transform, identityTransform);
                }
            }

            var prepared = new PreparedCompositionObject(
                PreparedCompositionKind.Path,
                destinationLayer,
                shape,
                PointF.Empty,
                SizeF.Empty,
                0,
                stroke,
                fillArgb,
                strokeArgb,
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                [],
                contours)
            {
                Distortions = distortions
            };
            if (bezierContours.Length > 0)
            {
                // Keep the unrounded transform available until the complete
                // compound path has been validated, including its tiny holes.
                for (var contourIndex = 0; contourIndex < bezierContours.Length; contourIndex++)
                {
                    var contour = bezierContours[contourIndex];
                    for (var nodeIndex = 0; nodeIndex < contour.Length; nodeIndex++)
                    {
                        var node = contour[nodeIndex];
                        contour[nodeIndex] = new PathBezierNode(
                            ProjectNode(node.Anchor, transform),
                            ProjectNode(node.IncomingControl, transform),
                            ProjectNode(node.OutgoingControl, transform));
                    }
                }

                prepared = prepared with { PathBezierContours = bezierContours };
            }

            return WithGradient(
                prepared,
                source,
                sourceObject,
                transform,
                identityTransform,
                workItem.Alpha,
                workItem.TintArgb);
        }

        if (shape == ShapeKind.Freeform && source.TryGetFreehandWorldPoints(sourceObject, out var freehand))
        {
            for (var pointIndex = 0; pointIndex < freehand.Length; pointIndex++)
            {
                freehand[pointIndex] = ProjectNode(freehand[pointIndex], transform);
            }
            var prepared = new PreparedCompositionObject(
                PreparedCompositionKind.Freehand,
                destinationLayer,
                shape,
                PointF.Empty,
                SizeF.Empty,
                0,
                stroke,
                fillArgb,
                strokeArgb,
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                freehand,
                [])
            {
                Distortions = distortions
            };
            if (source.TryGetFreehandBezierWorldNodes(sourceObject, out var freehandBezierNodes))
            {
                for (var nodeIndex = 0; nodeIndex < freehandBezierNodes.Length; nodeIndex++)
                {
                    var node = freehandBezierNodes[nodeIndex];
                    freehandBezierNodes[nodeIndex] = new PathBezierNode(
                        ProjectNode(node.Anchor, transform),
                        ProjectNode(node.IncomingControl, transform),
                        ProjectNode(node.OutgoingControl, transform));
                }

                prepared = prepared with { FreehandBezierNodes = freehandBezierNodes };
            }

            return WithGradient(
                prepared,
                source,
                sourceObject,
                transform,
                identityTransform,
                workItem.Alpha,
                workItem.TintArgb);
        }

        if (shape == ShapeKind.Line
            && source.TryGetLineEndpoint(sourceObject, startEndpoint: true, out var start)
            && source.TryGetLineEndpoint(sourceObject, startEndpoint: false, out var end))
        {
            var control1 = new PointF(source.CurveControlX[sourceObject], source.CurveControlY[sourceObject]);
            var control2 = new PointF(source.CurveControl2X[sourceObject], source.CurveControl2Y[sourceObject]);
            var transformedStart = TransformPoint(start, transform, identityTransform);
            var transformedControl1 = TransformPoint(control1, transform, identityTransform);
            var transformedControl2 = TransformPoint(control2, transform, identityTransform);
            var transformedEnd = TransformPoint(end, transform, identityTransform);
            var dx = transformedEnd.X - transformedStart.X;
            var dy = transformedEnd.Y - transformedStart.Y;
            var curveCenter = new PointF((transformedStart.X + transformedEnd.X) * 0.5f, (transformedStart.Y + transformedEnd.Y) * 0.5f);
            var curveSize = new SizeF(
                Math.Max(DrawingTopologyRules.MinStrokeSegmentUnits, MathF.Sqrt(dx * dx + dy * dy)),
                Math.Max(VectorUnits.FromPixels(3), stroke + VectorUnits.FromPixels(2)));
            return WithGradient(new PreparedCompositionObject(
                PreparedCompositionKind.Curve,
                destinationLayer,
                shape,
                curveCenter,
                curveSize,
                MathF.Atan2(dy, dx),
                stroke,
                fillArgb,
                strokeArgb,
                atoms,
                transformedStart,
                transformedControl1,
                transformedEnd,
                [],
                [],
                source.GetLineEndpointStyle(sourceObject, startEndpoint: true),
                source.GetLineEndpointStyle(sourceObject, startEndpoint: false))
            {
                Control2 = transformedControl2,
                Distortions = distortions
            }, source, sourceObject, transform, identityTransform, workItem.Alpha, workItem.TintArgb);
        }

        if (!identityTransform && HasShear(transform))
        {
            var skewContours = source.GetObjectBoundaryContours(sourceObject);
            for (var contourIndex = 0; contourIndex < skewContours.Length; contourIndex++)
            {
                var contour = skewContours[contourIndex];
                for (var pointIndex = 0; pointIndex < contour.Length; pointIndex++)
                {
                    contour[pointIndex] = TransformPoint(contour[pointIndex], transform, identityTransform);
                }
            }

            if (skewContours.Length > 0)
            {
                return WithGradient(new PreparedCompositionObject(
                    PreparedCompositionKind.Path,
                    destinationLayer,
                    ShapeKind.Path,
                    PointF.Empty,
                    SizeF.Empty,
                    0,
                    stroke,
                    fillArgb,
                    strokeArgb,
                    atoms,
                    PointF.Empty,
                    PointF.Empty,
                    PointF.Empty,
                    [],
                    skewContours)
                {
                    Distortions = distortions
                }, source, sourceObject, transform, identityTransform, workItem.Alpha, workItem.TintArgb);
            }
        }

        if (identityTransform)
        {
            return WithGradient(new PreparedCompositionObject(
                PreparedCompositionKind.Primitive,
                destinationLayer,
                shape,
                new PointF(source.X[sourceObject], source.Y[sourceObject]),
                new SizeF(source.Width[sourceObject], source.Height[sourceObject]),
                source.Angle[sourceObject],
                stroke,
                fillArgb,
                strokeArgb,
                atoms,
                PointF.Empty,
                PointF.Empty,
                PointF.Empty,
                [],
                [])
            {
                Distortions = distortions
            }, source, sourceObject, transform, identityTransform, workItem.Alpha, workItem.TintArgb);
        }

        var center = Transform(new PointF(source.X[sourceObject], source.Y[sourceObject]), transform);
        var sourceAngle = source.Angle[sourceObject];
        var cos = MathF.Cos(sourceAngle);
        var sin = MathF.Sin(sourceAngle);
        var widthAxis = Vector2.TransformNormal(new Vector2(cos * source.Width[sourceObject], sin * source.Width[sourceObject]), transform);
        var heightAxis = Vector2.TransformNormal(new Vector2(-sin * source.Height[sourceObject], cos * source.Height[sourceObject]), transform);
        var size = new SizeF(Math.Max(1, widthAxis.Length()), Math.Max(1, heightAxis.Length()));
        var angle = MathF.Atan2(widthAxis.Y, widthAxis.X);
        return WithGradient(new PreparedCompositionObject(
            PreparedCompositionKind.Primitive,
            destinationLayer,
            shape,
            center,
            size,
            angle,
            stroke,
            fillArgb,
            strokeArgb,
            atoms,
            PointF.Empty,
            PointF.Empty,
            PointF.Empty,
            [],
            [])
        {
            Distortions = distortions
        }, source, sourceObject, transform, identityTransform, workItem.Alpha, workItem.TintArgb);
    }

    // The ordinary composition path rounds world-space anchors and controls.
    // Only reuse authored contours when translation commutes with that grid.
    private static bool CanTranslateLocalPath(VectorScene source, int index, Matrix3x2 transform, PointF[][] samples)
    {
        if (transform.M11 != 1 || transform.M22 != 1 || transform.M12 != 0 || transform.M21 != 0
            || source.Angle[index] != 0 || !IsFinite(transform)
            || transform.M31 != MathF.Round(transform.M31) || transform.M32 != MathF.Round(transform.M32))
            return false;
        var origin = new PointF(source.X[index], source.Y[index]);
        var center = new PointF(origin.X + transform.M31, origin.Y + transform.M32);
        if (origin != VectorUnits.Quantize(origin) || !float.IsFinite(center.X) || !float.IsFinite(center.Y))
            return false;
        foreach (var contour in samples)
        {
            if (contour.Length < 3) return false;
            foreach (var point in contour)
                if (!OnGrid(point)) return false;
        }
        if (source.TryGetPathBezierLocalContours(index, out var curves))
            foreach (var contour in curves)
                foreach (var node in contour)
                    if (!OnGrid(node.Anchor) || !OnGrid(node.IncomingControl) || !OnGrid(node.OutgoingControl))
                        return false;
        return true;

        bool OnGrid(PointF point) => point == VectorUnits.Quantize(point)
            && (origin.X + point.X) + transform.M31 == center.X + point.X
            && (origin.Y + point.Y) + transform.M32 == center.Y + point.Y;
    }

    private static string WrapImportedSvgTint(string source, SizeF size, int tintArgb)
    {
        var width = Math.Max(1, size.Width);
        var height = Math.Max(1, size.Height);
        var encodedSource = Convert.ToBase64String(Encoding.UTF8.GetBytes(source));
        return FormattableString.Invariant($"""
            <svg xmlns="http://www.w3.org/2000/svg" data-v2d-asset-wrapper="1" xmlns:v2d="urn:vector-animation-engine:instance-appearance" v2d:multiply-tint="{(tintArgb & 0x00ffffff):X6}" width="{width:R}" height="{height:R}" viewBox="0 0 {width:R} {height:R}">
              <image width="{width:R}" height="{height:R}" preserveAspectRatio="none" href="data:image/svg+xml;base64,{encodedSource}"/>
            </svg>
            """);
    }

    private static bool TryTransformTileBounds(PointF center, SizeF size, Matrix3x2 transform,
        out PointF transformedCenter, out SizeF transformedSize)
    {
        transformedCenter = default;
        transformedSize = default;
        if (transform.M12 != 0 || transform.M21 != 0 || transform.M11 <= 0 || transform.M22 <= 0
            || !IsFinite(transform)) return false;

        // Adjacent tiles must transform the same source edge identically. Native odd-sized
        // bitmaps already have half-unit edges. Keep that precision in the composed bounds.
        static float Edge(double value, float scale, float offset) =>
            (float)(Math.Floor((value * scale + offset) * 2 + .5) * .5);
        var left = Edge(center.X - size.Width * .5, transform.M11, transform.M31);
        var right = Edge(center.X + size.Width * .5, transform.M11, transform.M31);
        var top = Edge(center.Y - size.Height * .5, transform.M22, transform.M32);
        var bottom = Edge(center.Y + size.Height * .5, transform.M22, transform.M32);
        var width = right - left;
        var height = bottom - top;
        if (!float.IsFinite(width) || !float.IsFinite(height) || width < 1 || height < 1) return false;
        transformedCenter = new(left + width * .5f, top + height * .5f);
        transformedSize = new(width, height);
        return true;
    }

    private static bool TryPrepareImportedSvgTransform(
        PointF center,
        SizeF size,
        float angle,
        Matrix3x2 parentTransform,
        out PointF transformedCenter,
        out SizeF transformedSize,
        out float transformedAngle)
    {
        transformedCenter = PointF.Empty;
        transformedSize = SizeF.Empty;
        transformedAngle = 0;
        if (!IsFinite(parentTransform)
            || !float.IsFinite(center.X)
            || !float.IsFinite(center.Y)
            || !float.IsFinite(size.Width)
            || !float.IsFinite(size.Height)
            || size.Width < 1
            || size.Height < 1
            || !float.IsFinite(angle))
        {
            return false;
        }

        var determinant = parentTransform.M11 * parentTransform.M22
            - parentTransform.M12 * parentTransform.M21;
        if (!float.IsFinite(determinant) || determinant <= 0)
        {
            return false;
        }

        var cosine = MathF.Cos(angle);
        var sine = MathF.Sin(angle);
        var widthAxis = Vector2.TransformNormal(
            new Vector2(cosine * size.Width, sine * size.Width),
            parentTransform);
        var heightAxis = Vector2.TransformNormal(
            new Vector2(-sine * size.Height, cosine * size.Height),
            parentTransform);
        var widthLength = widthAxis.Length();
        var heightLength = heightAxis.Length();
        var axisDot = Vector2.Dot(widthAxis, heightAxis);
        var axisProduct = widthLength * heightLength;
        if (!float.IsFinite(widthLength)
            || !float.IsFinite(heightLength)
            || widthLength < 1
            || heightLength < 1
            || !float.IsFinite(axisDot)
            || !float.IsFinite(axisProduct)
            || MathF.Abs(axisDot) > 0.000001f * axisProduct)
        {
            return false;
        }

        var transformedCenterVector = Vector2.Transform(new Vector2(center.X, center.Y), parentTransform);
        var candidateAngle = MathF.Atan2(widthAxis.Y, widthAxis.X);
        if (!float.IsFinite(transformedCenterVector.X)
            || !float.IsFinite(transformedCenterVector.Y)
            || !float.IsFinite(candidateAngle))
        {
            return false;
        }

        transformedCenter = VectorUnits.Quantize(new PointF(
            transformedCenterVector.X,
            transformedCenterVector.Y));
        transformedSize = new SizeF(
            Math.Max(1, VectorUnits.Quantize(widthLength)),
            Math.Max(1, VectorUnits.Quantize(heightLength)));
        transformedAngle = candidateAngle;
        return float.IsFinite(transformedCenter.X)
            && float.IsFinite(transformedCenter.Y)
            && float.IsFinite(transformedSize.Width)
            && float.IsFinite(transformedSize.Height);
    }

    private static (string Source, PointF Center, SizeF Size) WrapImportedSvgTransform(
        string source,
        PointF center,
        SizeF size,
        float angle,
        Matrix3x2 parentTransform)
    {
        var width = Math.Max(1, size.Width);
        var height = Math.Max(1, size.Height);
        var localToWorld = Matrix3x2.CreateTranslation(-width * 0.5f, -height * 0.5f)
            * Matrix3x2.CreateRotation(angle)
            * Matrix3x2.CreateTranslation(center.X, center.Y)
            * parentTransform;
        var corners = new[]
        {
            Vector2.Transform(Vector2.Zero, localToWorld),
            Vector2.Transform(new Vector2(width, 0), localToWorld),
            Vector2.Transform(new Vector2(width, height), localToWorld),
            Vector2.Transform(new Vector2(0, height), localToWorld)
        };
        var left = corners.Min(point => point.X);
        var top = corners.Min(point => point.Y);
        var right = corners.Max(point => point.X);
        var bottom = corners.Max(point => point.Y);
        var outputWidth = Math.Max(1, right - left);
        var outputHeight = Math.Max(1, bottom - top);
        localToWorld.M31 -= left;
        localToWorld.M32 -= top;

        var invariant = CultureInfo.InvariantCulture;
        var matrix = string.Join(" ", new[]
        {
            localToWorld.M11.ToString("R", invariant),
            localToWorld.M12.ToString("R", invariant),
            localToWorld.M21.ToString("R", invariant),
            localToWorld.M22.ToString("R", invariant),
            localToWorld.M31.ToString("R", invariant),
            localToWorld.M32.ToString("R", invariant)
        });
        var encodedSource = Convert.ToBase64String(Encoding.UTF8.GetBytes(source));
        var wrappedSource = FormattableString.Invariant($"""
            <svg xmlns="http://www.w3.org/2000/svg" data-v2d-asset-wrapper="1" width="{outputWidth:R}" height="{outputHeight:R}" viewBox="0 0 {outputWidth:R} {outputHeight:R}">
              <image width="{width:R}" height="{height:R}" preserveAspectRatio="none" transform="matrix({matrix})" href="data:image/svg+xml;base64,{encodedSource}"/>
            </svg>
            """);
        return (
            wrappedSource,
            VectorUnits.Quantize(new PointF(left + outputWidth * 0.5f, top + outputHeight * 0.5f)),
            VectorUnits.Quantize(new SizeF(outputWidth, outputHeight)));
    }

    private static PackedSceneObject PreparePackedObject(in CompositionWorkItem workItem)
    {
        var item = PrepareObject(workItem);
        if (item.Kind is PreparedCompositionKind.Path
            or PreparedCompositionKind.Freehand
            or PreparedCompositionKind.MixingStroke
            or PreparedCompositionKind.ImportedSvg
            or PreparedCompositionKind.Bitmap
            or PreparedCompositionKind.Text)
        {
            throw new InvalidOperationException("Sparse geometry cannot be written through the packed batch path.");
        }

        return new PackedSceneObject(
            item.DestinationLayer,
            item.Center,
            item.Size,
            item.Angle,
            item.Stroke,
            item.FillArgb,
            item.StrokeArgb,
            item.Atoms,
            item.Shape,
            item.Kind == PreparedCompositionKind.Curve ? item.Control : item.Center,
            item.Kind == PreparedCompositionKind.Curve ? item.Control2 : item.Center,
            item.StartEndpointStyle,
            item.EndEndpointStyle,
            item.LinearGradientEnabled,
            item.GradientKind,
            item.GradientStartArgb,
            item.GradientEndArgb,
            item.GradientStart,
            item.GradientEnd,
            item.GradientStops,
            item.ShapeVertexCount,
            item.QuadraticLineEditing);
    }

    private static int AppendPreparedObject(VectorScene destination, in PreparedCompositionObject item)
    {
        var index = item.Kind switch
        {
            _ when item.CachedCurve is { } cached => destination.CompositionCurves!.AppendCopy(
                destination, item.DestinationLayer, cached, Color.FromArgb(item.FillArgb),
                Color.FromArgb(item.StrokeArgb), item.Atoms),
            PreparedCompositionKind.ImportedSvg => destination.AppendImportedSvgObject(
                item.DestinationLayer,
                item.Center,
                item.Size,
                item.Angle,
                item.ImportedSvgSource,
                item.ImportedSvgName),
            PreparedCompositionKind.Bitmap => destination.AppendPackedObject(
                item.DestinationLayer, item.Center, item.Size, item.Angle, 0, Color.White.ToArgb(),
                Color.Transparent.ToArgb(), VectorScene.BitmapObjectAtomCount, ShapeKind.Bitmap, item.Center,
                bitmapObjectData: (item.BitmapObjectData
                    ?? throw new InvalidOperationException("Prepared bitmap composition is missing its image payload.")).WithPlacedSize(item.Size),
                preserveTileBounds: item.BitmapObjectData.UsesAlignedTileEdges),
            PreparedCompositionKind.Text => destination.AppendTextObject(
                item.DestinationLayer,
                item.Center,
                item.Size,
                item.Angle,
                item.TextObjectData
                    ?? throw new InvalidOperationException("Prepared text composition is missing its editable payload."),
                item.FillArgb),
            PreparedCompositionKind.Path => item.UseSourceLocalPathGeometry
                ? item.PathBezierContours.Length > 0
                    ? destination.AppendPathBezierObjectLocalContours(
                        item.DestinationLayer,
                        item.Center,
                        item.Size,
                        item.Angle,
                        item.Contours,
                        item.PathBezierContours,
                        item.Stroke,
                        Color.FromArgb(item.FillArgb),
                        Color.FromArgb(item.StrokeArgb),
                        item.Atoms,
                        item.ShapeVertexCount)
                    : destination.AppendPathObjectLocalContours(
                        item.DestinationLayer,
                        item.Center,
                        item.Size,
                        item.Angle,
                        item.Contours,
                        item.Stroke,
                        Color.FromArgb(item.FillArgb),
                        Color.FromArgb(item.StrokeArgb),
                        item.Atoms,
                        item.ShapeVertexCount)
                : item.PathBezierContours.Length > 0
                    ? destination.AppendComposedPathBezierObjectContours(
                        item.DestinationLayer,
                        item.PathBezierContours,
                        item.Stroke,
                        Color.FromArgb(item.FillArgb),
                        Color.FromArgb(item.StrokeArgb),
                        item.Atoms, item.Curve)
                    : destination.AppendPathObjectContours(
                        item.DestinationLayer,
                        item.Contours,
                        item.Stroke,
                        Color.FromArgb(item.FillArgb),
                        Color.FromArgb(item.StrokeArgb),
                        item.Atoms),
            PreparedCompositionKind.Freehand => item.FreehandBezierNodes.Length >= 2
                ? destination.AppendComposedFreehandBezierStroke(
                    item.DestinationLayer,
                    item.FreehandBezierNodes,
                    item.Points,
                    item.Stroke,
                    Color.FromArgb(item.StrokeArgb),
                    item.Atoms, item.Curve)
                : destination.AppendFreehandStroke(
                    item.DestinationLayer,
                    item.Points,
                    item.Stroke,
                    Color.FromArgb(item.StrokeArgb),
                    item.Atoms),
            PreparedCompositionKind.MixingStroke => item.MixingRegion is { } mixingRegion
                ? destination.AppendMixingBrushRegion(
                    item.DestinationLayer,
                    mixingRegion,
                    item.Atoms)
                : destination.AppendMixingBrushStroke(
                    item.DestinationLayer,
                    item.MixingSamples,
                    item.Atoms),
            PreparedCompositionKind.Curve => destination.AppendPackedObject(
                item.DestinationLayer,
                item.Center,
                item.Size,
                item.Angle,
                item.Stroke,
                item.FillArgb,
                item.StrokeArgb,
                item.Atoms,
                ShapeKind.Line,
                item.Control,
                item.StartEndpointStyle,
                item.EndEndpointStyle,
                item.ShapeVertexCount,
                curveControl2: item.Control2),
            _ => destination.AppendPackedObject(
                item.DestinationLayer,
                item.Center,
                item.Size,
                item.Angle,
                item.Stroke,
                item.FillArgb,
                item.StrokeArgb,
                item.Atoms,
                item.Shape,
                item.Center,
                item.StartEndpointStyle,
                item.EndEndpointStyle,
                item.ShapeVertexCount,
                curveControl2: item.Center)
        };
        if (index >= 0)
        {
            if (item.ImportedSvgAssetId.Length > 0
                && !destination.TrySetImportedSvgAsset(index, item.ImportedSvgAssetId))
                throw new InvalidOperationException("The composed SVG asset reference could not be retained.");
            if (item.SvgStrokeStyle is { } svgStyle) destination.SetSvgStrokeStyle(index, svgStyle);
            destination.FillAutoMergeProtected[index] = item.FillAutoMergeProtected;
            destination.QuadraticLineEditing[index] = item.QuadraticLineEditing;
            if (item.Kind is PreparedCompositionKind.ImportedSvg or PreparedCompositionKind.Bitmap)
            {
                destination.Argb[index] = item.FillArgb;
            }
            if (item.Distortions.Length > 0) destination.SetObjectDistortionsForComposition(index, item.Distortions);
        }
        if (index >= 0 && item.LinearGradientEnabled)
        {
            destination.SetGradientPaint(
                index,
                item.GradientKind,
                item.GradientStops,
                item.GradientStart,
                item.GradientEnd);
            if (item.GradientPath.Length > 1) destination.SetGradientPath(index, item.GradientPath);
            if (item.ShapeGradientMappingContours.Length > 0)
            {
                destination.SetShapeGradientMapping(index, item.ShapeGradientMappingContours);
            }
        }

        return index;
    }

    private static PreparedCompositionObject WithGradient(
        PreparedCompositionObject item,
        VectorScene source,
        int sourceObject,
        Matrix3x2 transform,
        bool identityTransform,
        float alpha,
        int tintArgb,
        bool preserveSourceGeometry = false)
    {
        item = item with
        {
            SvgStrokeStyle = source.GetSvgStrokeStyle(sourceObject),
            ShapeVertexCount = source.GetShapeVertexCount(sourceObject),
            FillAutoMergeProtected = source.FillAutoMergeProtected[sourceObject],
            QuadraticLineEditing = source.IsQuadraticLine(sourceObject)
        };
        if (!source.HasGradient(sourceObject)) return item;
        return TransformGradient(item, source, sourceObject, transform, identityTransform, alpha, tintArgb, preserveSourceGeometry);
    }

    // Only gradient objects need a closure over the transform and the tint.
    private static PreparedCompositionObject TransformGradient(in PreparedCompositionObject item,
        VectorScene source, int sourceObject, Matrix3x2 transform, bool identityTransform,
        float alpha, int tintArgb, bool preserveSourceGeometry)
    {
        return item with
        {
            LinearGradientEnabled = true,
            GradientKind = source.GetGradientKind(sourceObject),
            GradientStartArgb = ApplyInstanceAppearance(source.GradientStartArgb[sourceObject], alpha, tintArgb),
            GradientEndArgb = ApplyInstanceAppearance(source.GradientEndArgb[sourceObject], alpha, tintArgb),
            GradientStart = preserveSourceGeometry
                ? source.GetGradientStart(sourceObject)
                : TransformPoint(source.GetGradientStart(sourceObject), transform, identityTransform),
            GradientEnd = preserveSourceGeometry
                ? source.GetGradientEnd(sourceObject)
                : TransformPoint(source.GetGradientEnd(sourceObject), transform, identityTransform),
            GradientStops = source.GetGradientStops(sourceObject)
                .Select(stop => new GradientStop(stop.Position, ApplyInstanceAppearance(stop.Argb, alpha, tintArgb)))
                .ToArray(),
            GradientPath = source.TryGetGradientPathWorldPoints(sourceObject, out var gradientPath)
                ? preserveSourceGeometry
                    ? gradientPath
                    : gradientPath.Select(point => TransformPoint(point, transform, identityTransform)).ToArray()
                : [],
            ShapeGradientMappingContours = source.TryGetShapeGradientMappingWorldContours(sourceObject, out var mappingContours)
                ? preserveSourceGeometry
                    ? mappingContours
                    : mappingContours
                        .Select(contour => contour.Select(point => TransformPoint(point, transform, identityTransform)).ToArray())
                        .ToArray()
                : []
        };
    }

    private static bool TryPrepareEditableTextTransform(
        VectorScene source,
        int sourceObject,
        Matrix3x2 transform,
        bool identityTransform,
        float determinant,
        out PointF center,
        out SizeF size,
        out float angle)
    {
        PrepareApproximateObjectTransform(
            source,
            sourceObject,
            transform,
            identityTransform,
            out center,
            out size,
            out angle,
            out var widthAxis,
            out var heightAxis);
        var widthLength = widthAxis.Length();
        var heightLength = heightAxis.Length();
        var axisDot = Vector2.Dot(widthAxis, heightAxis);
        return determinant > 0
            && widthLength > 0
            && heightLength > 0
            && Math.Abs(axisDot) <= 0.0001f * widthLength * heightLength;
    }

    private static void PrepareApproximateObjectTransform(
        VectorScene source,
        int sourceObject,
        Matrix3x2 transform,
        bool identityTransform,
        out PointF center,
        out SizeF size,
        out float angle)
    {
        PrepareApproximateObjectTransform(
            source,
            sourceObject,
            transform,
            identityTransform,
            out center,
            out size,
            out angle,
            out _,
            out _);
    }

    private static void PrepareApproximateObjectTransform(
        VectorScene source,
        int sourceObject,
        Matrix3x2 transform,
        bool identityTransform,
        out PointF center,
        out SizeF size,
        out float angle,
        out Vector2 widthAxis,
        out Vector2 heightAxis)
    {
        var sourceAngle = source.Angle[sourceObject];
        var cosine = MathF.Cos(sourceAngle);
        var sine = MathF.Sin(sourceAngle);
        if (identityTransform)
        {
            center = new PointF(source.X[sourceObject], source.Y[sourceObject]);
            size = new SizeF(source.Width[sourceObject], source.Height[sourceObject]);
            angle = sourceAngle;
            widthAxis = new Vector2(cosine * size.Width, sine * size.Width);
            heightAxis = new Vector2(-sine * size.Height, cosine * size.Height);
            return;
        }

        center = Transform(new PointF(source.X[sourceObject], source.Y[sourceObject]), transform);
        widthAxis = Vector2.TransformNormal(
            new Vector2(cosine * source.Width[sourceObject], sine * source.Width[sourceObject]),
            transform);
        heightAxis = Vector2.TransformNormal(
            new Vector2(-sine * source.Height[sourceObject], cosine * source.Height[sourceObject]),
            transform);
        size = new SizeF(Math.Max(1, widthAxis.Length()), Math.Max(1, heightAxis.Length()));
        angle = MathF.Atan2(widthAxis.Y, widthAxis.X);
    }

    private static int MultiplyTintArgb(int first, int second)
    {
        return unchecked((int)0xff000000)
            | (MultiplyColorChannel((first >>> 16) & 0xff, (second >>> 16) & 0xff) << 16)
            | (MultiplyColorChannel((first >>> 8) & 0xff, (second >>> 8) & 0xff) << 8)
            | MultiplyColorChannel(first & 0xff, second & 0xff);
    }

    private static int ApplyInstanceAppearance(int argb, float alpha, int tintArgb)
    {
        var resultAlpha = (int)Math.Clamp(((argb >>> 24) & 0xff) * alpha, 0f, 255f);
        return (resultAlpha << 24)
            | (MultiplyColorChannel((argb >>> 16) & 0xff, (tintArgb >>> 16) & 0xff) << 16)
            | (MultiplyColorChannel((argb >>> 8) & 0xff, (tintArgb >>> 8) & 0xff) << 8)
            | MultiplyColorChannel(argb & 0xff, tintArgb & 0xff);
    }

    private static int MultiplyColorChannel(int first, int second) => (first * second + 127) / 255;

    private static Matrix3x2 InstanceMatrix(
        DrawingObjectDefinition drawingObject,
        DrawingObjectInstanceDefinition instance,
        int frame)
    {
        return InstanceMatrix(drawingObject, instance.EvaluateState(frame));
    }

    private static Matrix3x2 InstanceMatrix(
        DrawingObjectDefinition drawingObject,
        InstanceFrameState state)
    {
        return Matrix3x2.CreateTranslation(-drawingObject.Anchor.X, -drawingObject.Anchor.Y)
            * DrawingObjectInstanceDefinition.CreatePlanarTransform(state);
    }

    private static Matrix4x4 InstanceSpatialMatrix(
        DrawingObjectDefinition drawingObject,
        DrawingObjectInstanceDefinition instance,
        int frame)
    {
        return InstanceSpatialMatrix(drawingObject, instance.EvaluateState(frame));
    }

    private static Matrix4x4 InstanceSpatialMatrix(
        DrawingObjectDefinition drawingObject,
        InstanceFrameState state)
    {
        if (InstanceSpatialIsPlanar(state)) return Lift(InstanceMatrix(drawingObject, state));
        return Matrix4x4.CreateTranslation(-drawingObject.Anchor.X, -drawingObject.Anchor.Y, 0)
            * DrawingObjectInstanceDefinition.CreateSpatialTransform(state);
    }

    private static Vector3 CreateRootExtrusionVector(
        InstanceFrameState state,
        Matrix4x4 spatialTransform)
    {
        return state.ScaleZ == 0
            ? Vector3.Zero
            : Vector3.TransformNormal(Vector3.UnitZ, spatialTransform);
    }

    private static SceneCompositionObjectPose CreateObjectPose(
        Matrix3x2 flattenedTransform,
        Matrix4x4 spatialTransform,
        bool spatialIsPlanar,
        Vector3 extrusionVector)
    {
        var flatStrokeScale = MathF.Sqrt(Math.Abs(
            flattenedTransform.M11 * flattenedTransform.M22
            - flattenedTransform.M12 * flattenedTransform.M21));
        if (!float.IsFinite(flatStrokeScale)) flatStrokeScale = 1f;
        if (spatialIsPlanar)
        {
            return new SceneCompositionObjectPose(
                Matrix4x4.Identity,
                extrusionVector,
                flatStrokeScale);
        }
        if (!IsFinite(flattenedTransform)
            || !IsFinite(spatialTransform)
            || !Matrix3x2.Invert(flattenedTransform, out var inverse)
            || !IsFinite(inverse))
        {
            // A collapsed flat plane has no unique inverse, so retain its finite flattened presentation.
            return new SceneCompositionObjectPose(
                Matrix4x4.Identity,
                extrusionVector,
                flatStrokeScale);
        }

        var flatToScene = Lift(inverse) * spatialTransform;
        if (!IsFinite(flatToScene))
        {
            return new SceneCompositionObjectPose(
                Matrix4x4.Identity,
                extrusionVector,
                flatStrokeScale);
        }
        return new SceneCompositionObjectPose(
            IsNearlyIdentity(flatToScene) ? Matrix4x4.Identity : flatToScene,
            extrusionVector,
            flatStrokeScale);
    }

    private static bool InstanceSpatialIsPlanar(DrawingObjectInstanceDefinition instance, int frame)
    {
        return InstanceSpatialIsPlanar(instance.EvaluateState(frame));
    }

    private static bool InstanceSpatialIsPlanar(InstanceFrameState state)
    {
        var effectiveZ = state.Z + state.ScalePivot.Z * (1f - state.ScaleZ);
        return effectiveZ == 0
            && state.RotationX == 0
            && state.RotationY == 0
            && (state.ScaleZ == 0 || state.ScaleZ == 1);
    }

    private static Matrix4x4 Lift(Matrix3x2 transform)
    {
        return new Matrix4x4(
            transform.M11, transform.M12, 0, 0,
            transform.M21, transform.M22, 0, 0,
            0, 0, 1, 0,
            transform.M31, transform.M32, 0, 1);
    }

    private static bool IsFinite(Matrix3x2 transform)
    {
        return float.IsFinite(transform.M11)
            && float.IsFinite(transform.M12)
            && float.IsFinite(transform.M21)
            && float.IsFinite(transform.M22)
            && float.IsFinite(transform.M31)
            && float.IsFinite(transform.M32);
    }

    private static bool IsFinite(Matrix4x4 transform)
    {
        return float.IsFinite(transform.M11)
            && float.IsFinite(transform.M12)
            && float.IsFinite(transform.M13)
            && float.IsFinite(transform.M14)
            && float.IsFinite(transform.M21)
            && float.IsFinite(transform.M22)
            && float.IsFinite(transform.M23)
            && float.IsFinite(transform.M24)
            && float.IsFinite(transform.M31)
            && float.IsFinite(transform.M32)
            && float.IsFinite(transform.M33)
            && float.IsFinite(transform.M34)
            && float.IsFinite(transform.M41)
            && float.IsFinite(transform.M42)
            && float.IsFinite(transform.M43)
            && float.IsFinite(transform.M44);
    }

    private static bool IsNearlyIdentity(Matrix4x4 transform)
    {
        return NearlyEqual(transform.M11, 1) && NearlyEqual(transform.M12, 0)
            && NearlyEqual(transform.M13, 0) && NearlyEqual(transform.M14, 0)
            && NearlyEqual(transform.M21, 0) && NearlyEqual(transform.M22, 1)
            && NearlyEqual(transform.M23, 0) && NearlyEqual(transform.M24, 0)
            && NearlyEqual(transform.M31, 0) && NearlyEqual(transform.M32, 0)
            && NearlyEqual(transform.M33, 1) && NearlyEqual(transform.M34, 0)
            && NearlyEqual(transform.M41, 0) && NearlyEqual(transform.M42, 0)
            && NearlyEqual(transform.M43, 0) && NearlyEqual(transform.M44, 1);
    }

    private static bool NearlyEqual(float value, float expected)
    {
        return Math.Abs(value - expected) <= 0.00001f * Math.Max(1f, Math.Max(Math.Abs(value), Math.Abs(expected)));
    }

    private static bool HasShear(Matrix3x2 transform)
    {
        var axisDot = transform.M11 * transform.M21 + transform.M12 * transform.M22;
        var scale = Math.Max(1, MathF.Sqrt(
            transform.M11 * transform.M11
            + transform.M12 * transform.M12
            + transform.M21 * transform.M21
            + transform.M22 * transform.M22));
        return Math.Abs(axisDot) > 0.0001f * scale * scale;
    }

    private static PointF ProjectNode(PointF point, Matrix3x2 transform)
    {
        var transformed = Vector2.Transform(new Vector2(point.X, point.Y), transform);
        return new PointF(transformed.X, transformed.Y);
    }

    private static PointF Transform(PointF point, Matrix3x2 transform) => VectorUnits.Quantize(ProjectNode(point, transform));

    private static PointF TransformPoint(PointF point, Matrix3x2 transform, bool identityTransform)
    {
        return identityTransform ? VectorUnits.Quantize(point) : Transform(point, transform);
    }
}
