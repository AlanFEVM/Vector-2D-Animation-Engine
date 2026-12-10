using System.Numerics;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private Dictionary<SceneCompositionMaskClip, Matrix4x4>? _shotParallaxMaskTransforms;

    internal IReadOnlyDictionary<string, Matrix4x4>? ResolveShotParallaxLayers(
        SceneShotSettings settings, SceneShotSettings? parallaxAnchor)
    {
        if (!settings.Parallax.Enabled || settings.Parallax.Strength <= 0 || !settings.PinsPlanarRotation
            || _referenceSceneDefinition is not { } definition
            || _sceneCompositionResult is null || !ReferenceEquals(_sceneCompositionResultScene, Scene)) return null;

        var selectedShotId = _shotFrameDisplays.FirstOrDefault(frame => frame.Selected).Id;
        var anchor = parallaxAnchor ?? (!string.IsNullOrEmpty(selectedShotId)
            ? definition.ResolveShotParallaxAnchor(selectedShotId, Frame)
            : settings with { X = 0, Y = 0, Z = settings.Parallax.SizeAnchorZ });
        var layers = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        foreach (var layer in definition.Layers)
        {
            if (!layer.ParallaxEnabled) continue;
            var transform = settings.Parallax.ResolveTransform(settings, layer.ParallaxDepth, anchor);
            if (transform != Matrix4x4.Identity) layers.Add(layer.Id, transform);
        }
        return layers;
    }

    internal IDisposable? BeginShotParallax(IReadOnlyDictionary<string, Matrix4x4>? layerTransforms,
        (int Start, int End)? batchedLayers = null)
    {
        if (layerTransforms is not { Count: > 0 } || _referenceSceneDefinition is not { } definition
            || _sceneCompositionResult is not { } composition
            || !ReferenceEquals(_sceneCompositionResultScene, Scene)) return null;
        var instanceLayers = definition.Instances.ToDictionary(instance => instance.Id,
            instance => instance.SceneLayerId, StringComparer.Ordinal);
        var poseCount = composition.ObjectPoses.Count;
        var parents = _sceneCompositionMaskClips.Length == 0 ? null : Enumerable.Range(0, poseCount).ToArray();
        int Root(int index)
        {
            if (parents is null) return index;
            while (parents[index] != index)
            {
                parents[index] = parents[parents[index]];
                index = parents[index];
            }
            return index;
        }
        foreach (var clip in _sceneCompositionMaskClips)
        {
            if (parents is null || !ReferenceEquals(clip.TargetScene, Scene)) continue;
            var first = -1;
            foreach (var index in clip.TargetObjectIndices.Order())
            {
                if ((uint)index >= parents.Length) continue;
                if (first < 0) first = index;
                else
                {
                    var firstRoot = Root(first);
                    var currentRoot = Root(index);
                    parents[Math.Max(firstRoot, currentRoot)] = Math.Min(firstRoot, currentRoot);
                }
            }
        }
        Matrix4x4 ResolveTransform(int index)
        {
            composition.TryGetOwner(Root(index), out var owner);
            var rootId = string.IsNullOrEmpty(owner.RootInstanceId) ? owner.InstanceId : owner.RootInstanceId;
            var layerId = owner.SceneLayerId;
            if (!string.IsNullOrEmpty(rootId)) instanceLayers.TryGetValue(rootId, out layerId);
            return !string.IsNullOrEmpty(layerId)
                && layerTransforms.TryGetValue(layerId, out var transform) ? transform : Matrix4x4.Identity;
        }
        var maskTransforms = new Dictionary<SceneCompositionMaskClip, Matrix4x4>();
        foreach (var clip in _sceneCompositionMaskClips)
        {
            if (!ReferenceEquals(clip.TargetScene, Scene)) continue;
            foreach (var index in clip.TargetObjectIndices)
            {
                if ((uint)index >= poseCount) continue;
                maskTransforms[clip] = ResolveTransform(index);
                break;
            }
        }
        var poses = composition.CopyPoses();
        var posesChanged = false;
        for (var index = 0; index < poses.Length; index++)
        {
            // Baked terrain takes its layer transform directly at tile submission.
            if (batchedLayers is { } range && poses.Length == Scene.ObjectCount
                && Scene.ObjectLayer[index] >= range.Start && Scene.ObjectLayer[index] < range.End) continue;
            var transform = ResolveTransform(index);
            if (transform == Matrix4x4.Identity) continue;
            var pose = poses[index];
            poses[index] = pose with
            {
                FlatToScene = pose.FlatToScene * transform,
                ExtrusionVector = Vector3.TransformNormal(pose.ExtrusionVector, transform)
            };
            posesChanged = true;
        }
        if (!posesChanged)
        {
            // Every object renders through the batched tile path, so the parallax
            // layer transforms are applied to the chunk bitmaps directly. Keeping
            // the composition identity lets the render plan and projection caches
            // stay warm instead of rebuilding the whole scene every frame.
            return null;
        }
        var projectedComposition = composition.WithPoses(poses);
        var scope = new ShotParallaxScope(this, composition, _sceneCompositionHasSpatialPoses, _shotParallaxMaskTransforms);
        _shotParallaxMaskTransforms = maskTransforms;
        _sceneCompositionResult = projectedComposition;
        _sceneCompositionHasSpatialPoses = true;
        return scope;
    }

    private PointF[][] ApplyShotParallaxToMask(SceneCompositionMaskClip clip, PointF[][] contours)
    {
        if (_shotParallaxMaskTransforms?.TryGetValue(clip, out var transform) != true) return contours;
        return contours.Select(contour => contour.Select(point =>
        {
            var mapped = Vector3.Transform(new Vector3(point.X, point.Y, 0), transform);
            return new PointF(mapped.X, mapped.Y);
        }).ToArray()).ToArray();
    }

    private sealed class ShotParallaxScope : IDisposable
    {
        private readonly StageControl _stage;
        private readonly SceneCompositionResult _composition;
        private readonly bool _hasSpatialPoses;
        private readonly Dictionary<SceneCompositionMaskClip, Matrix4x4>? _masks;
        private readonly Reference3DRenderPlanCacheEntry[] _renderPlans;
        private readonly long _surfaceBytes;

        public ShotParallaxScope(StageControl stage, SceneCompositionResult composition,
            bool hasSpatialPoses, Dictionary<SceneCompositionMaskClip, Matrix4x4>? masks)
        {
            _stage = stage;
            _composition = composition;
            _hasSpatialPoses = hasSpatialPoses;
            _masks = masks;
            _renderPlans = stage._reference3DRenderPlanCache.ToArray();
            _surfaceBytes = stage._reference3DRenderPlanSurfaceBytes;
            stage._reference3DRenderPlanCache.Clear();
            stage._reference3DRenderPlanSurfaceBytes = 0;
        }

        public void Dispose()
        {
            _stage._sceneCompositionResult = _composition;
            _stage._sceneCompositionHasSpatialPoses = _hasSpatialPoses;
            _stage._shotParallaxMaskTransforms = _masks;
            foreach (var plan in _stage._reference3DRenderPlanCache) plan.Dispose();
            _stage._reference3DRenderPlanCache.Clear();
            _stage._reference3DRenderPlanCache.AddRange(_renderPlans);
            _stage._reference3DRenderPlanSurfaceBytes = _surfaceBytes;
        }
    }
}
