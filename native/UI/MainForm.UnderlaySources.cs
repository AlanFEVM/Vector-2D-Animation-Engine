namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    // One UI-thread snapshot per LRU, shared by every derived underlay.
    // Instance poses, nested placements and anchors can change without a
    // geometry revision. Compare the values, including key order, on reuse.
    private sealed class UnderlaySources
    {
        private const int MaximumStates = 8192;
        private readonly record struct Layer(SceneLayerDefinition Source, string Name,
            SceneLayerKind Kind, string Parent, string Mask, bool Visible, LayerBlendMode Blend,
            int Color, bool Outline, VectorScene? MaskScene)
        {
            internal static Layer Read(SceneLayerDefinition layer) => new(layer, layer.Name, layer.Kind,
                layer.ParentLayerId, layer.MaskLayerId, layer.Visible, layer.BlendMode, layer.ColorArgb,
                layer.Outline, layer.MaskScene);
        }

        private readonly record struct Source(DrawingObjectDefinition Symbol, PointF Anchor,
            long Geometry, long Summary, long Content, long Presentation, long Timeline, int Instances)
        {
            internal static Source Read(DrawingObjectDefinition symbol) => new(symbol, symbol.Anchor,
                symbol.Scene.GeometryRevision, symbol.Scene.SummaryRevision, symbol.Scene.ActiveContentRevision,
                symbol.Scene.LayerPresentationRevision, symbol.Timeline.Revision, symbol.Instances.Count);
        }

        private readonly record struct Placement(DrawingObjectInstanceDefinition Instance, string Name,
            string LayerId, bool Hidden, bool Locked, InstanceFrameState Base, SpatialOpticalMaterial? Material,
            InstanceStateKeyframe[] Keys)
        {
            internal static Placement Read(DrawingObjectInstanceDefinition instance) => new(instance, instance.Name,
                instance.SceneLayerId, instance.EditorHidden, instance.EditorLocked, instance.EvaluateState(0),
                instance.OpticalMaterialOverride, instance.StateKeyframes.ToArray());

            internal bool Matches(DrawingObjectInstanceDefinition instance)
            {
                if (!ReferenceEquals(Instance, instance) || Name != instance.Name || LayerId != instance.SceneLayerId
                    || Hidden != instance.EditorHidden || Locked != instance.EditorLocked
                    || Material != instance.OpticalMaterialOverride
                    || Base != instance.EvaluateState(0) || Keys.Length != instance.StateKeyframes.Count) return false;
                for (var i = 0; i < Keys.Length; i++)
                    if (Keys[i] != instance.StateKeyframes[i]) return false;
                return true;
            }
        }

        private readonly Layer[] _layers;
        private readonly Source[] _sources;
        private readonly Placement[] _placements;
        private readonly int _roots;
        private readonly long _timeline;
        private readonly long _drawingTimeline;
        private readonly (long Geometry, long Summary, long ActiveContent, long Presentation) _host;

        private UnderlaySources(SceneDefinition scene, IReadOnlyList<DrawingObjectDefinition> symbols, int count)
        {
            _host = SceneCompositionDirectRevisions(scene);
            _timeline = scene.TimelineRevision;
            _drawingTimeline = scene.DrawingScene.Timeline.Revision;
            _layers = scene.Layers.Select(Layer.Read).ToArray();
            _sources = symbols.Select(Source.Read).ToArray();
            _roots = scene.Instances.Count;
            _placements = new Placement[count];
            var index = 0;
            foreach (var instance in scene.Instances) _placements[index++] = Placement.Read(instance);
            foreach (var symbol in symbols)
                foreach (var instance in symbol.Instances) _placements[index++] = Placement.Read(instance);
        }

        internal static UnderlaySources? Capture(SceneDefinition scene, IReadOnlyList<DrawingObjectDefinition> symbols)
        {
            // Oversized instance graphs continue through the ordinary composition path.
            if (scene.Layers.Count > MaximumStates || symbols.Count > MaximumStates) return null;
            var count = 0;
            long states = 0;
            bool Fits(IReadOnlyList<DrawingObjectInstanceDefinition> instances)
            {
                foreach (var instance in instances)
                {
                    count++;
                    states += 1L + instance.StateKeyframes.Count;
                    if (states > MaximumStates) return false;
                }
                return true;
            }
            if (!Fits(scene.Instances)) return null;
            foreach (var symbol in symbols)
                if (!Fits(symbol.Instances)) return null;
            return new UnderlaySources(scene, symbols, count);
        }

        internal bool Matches(SceneDefinition scene, IReadOnlyList<DrawingObjectDefinition> symbols)
        {
            if (_timeline != scene.TimelineRevision || _drawingTimeline != scene.DrawingScene.Timeline.Revision
                || _host != SceneCompositionDirectRevisions(scene) || _layers.Length != scene.Layers.Count
                || _roots != scene.Instances.Count || _sources.Length != symbols.Count) return false;
            for (var i = 0; i < _layers.Length; i++)
                if (_layers[i] != Layer.Read(scene.Layers[i])) return false;
            var placement = 0;
            for (; placement < _roots; placement++)
                if (!_placements[placement].Matches(scene.Instances[placement])) return false;
            for (var i = 0; i < _sources.Length; i++)
            {
                var symbol = symbols[i];
                if (_sources[i] != Source.Read(symbol)) return false;
                for (var j = 0; j < symbol.Instances.Count; j++)
                    if (!_placements[placement++].Matches(symbol.Instances[j])) return false;
            }
            return true;
        }
    }
}
