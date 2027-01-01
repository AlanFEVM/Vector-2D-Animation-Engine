namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    // One UI-thread snapshot per LRU, shared by every derived underlay.
    // Instance poses, nested placements and anchors can change without a
    // geometry revision. Instance state stamps cover both base poses and key edits.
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

            internal bool Matches(DrawingObjectDefinition symbol) =>
                ReferenceEquals(Symbol, symbol) && Anchor == symbol.Anchor && Instances == symbol.Instances.Count
                && Geometry == symbol.Scene.GeometryRevision && Summary == symbol.Scene.SummaryRevision
                && Content == symbol.Scene.ActiveContentRevision && Presentation == symbol.Scene.LayerPresentationRevision
                && Timeline == symbol.Timeline.Revision;
        }

        private readonly record struct Placement(DrawingObjectInstanceDefinition Instance, long State)
        {
            internal static Placement Read(DrawingObjectInstanceDefinition instance) =>
                new(instance, instance.StateRevision);

            internal bool Matches(DrawingObjectInstanceDefinition instance) =>
                ReferenceEquals(Instance, instance) && State == instance.StateRevision;
        }

        private readonly Layer[] _layers;
        private readonly CompositionWatch _watch = new();
        private readonly Source[] _sources;
        private readonly Placement[]? _placements;
        private readonly List<(int Frame, object Key)> _recentImages = [];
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
            if (count >= 0)
            {
                _placements = new Placement[count];
                var index = 0;
                foreach (var instance in scene.Instances) _placements[index++] = Placement.Read(instance);
                foreach (var symbol in symbols)
                    foreach (var instance in symbol.Instances) _placements[index++] = Placement.Read(instance);
            }
            scene.WatchPlacements(_watch);
            foreach (var symbol in symbols) symbol.WatchComposition(_watch);
        }

        internal static UnderlaySources? Capture(SceneDefinition scene, IReadOnlyList<DrawingObjectDefinition> symbols)
        {
            // A large graph can still use the same invalidation watch without
            // retaining a second copy of all placement identities. Multiple
            // writers then require a full rebuild.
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
            if (!Fits(scene.Instances)) return new UnderlaySources(scene, symbols, -1);
            foreach (var symbol in symbols)
                if (!Fits(symbol.Instances)) return new UnderlaySources(scene, symbols, -1);
            return new UnderlaySources(scene, symbols, count);
        }

        // The same validated inputs can reproduce a frame even after its
        // editable geometry has left the atom-limited cache. The renderer
        // separately checks the actual view, revisions and external images.
        internal bool HasRecentImage(int frame)
        {
            foreach (var item in _recentImages)
                if (item.Frame == frame) return true;
            return false;
        }

        internal object ImageKeyFor(int frame, object? existing = null)
        {
            for (int i = _recentImages.Count - 1; i >= 0; i--)
            {
                var item = _recentImages[i];
                if (item.Frame != frame) continue;
                _recentImages.RemoveAt(i);
                _recentImages.Add(item);
                return item.Key;
            }
            if (_recentImages.Count == MaximumSceneFrameCompositions) _recentImages.RemoveAt(0);
            var key = existing ?? new object();
            _recentImages.Add((frame, key));
            return key;
        }

        internal bool Matches(SceneDefinition scene, IReadOnlyList<DrawingObjectDefinition> symbols,
            DrawingObjectInstanceDefinition? movedRoot = null)
        {
            if (_timeline != scene.TimelineRevision || _drawingTimeline != scene.DrawingScene.Timeline.Revision
                || _host != SceneCompositionDirectRevisions(scene) || _layers.Length != scene.Layers.Count
                || _roots != scene.Instances.Count || _sources.Length != symbols.Count) return false;
            for (var i = 0; i < _layers.Length; i++)
                if (_layers[i] != Layer.Read(scene.Layers[i])) return false;
            // Project membership may change independently of any symbol.
            // While the watch is intact compare only the ordered references,
            // avoiding the scattered scene, track and placement reads.
            if (!_watch.Changed || movedRoot is not null && _watch.ChangedOnly(movedRoot))
            {
                for (var i = 0; i < _sources.Length; i++)
                    if (!ReferenceEquals(_sources[i].Symbol, symbols[i])) return false;
                return true;
            }
            if (_placements is null) return false;
            var placement = 0;
            for (; placement < _roots; placement++)
                if (!_placements[placement].Matches(scene.Instances[placement])) return false;
            for (var i = 0; i < _sources.Length; i++)
            {
                var symbol = symbols[i];
                if (!_sources[i].Matches(symbol)) return false;
                for (var j = 0; j < symbol.Instances.Count; j++)
                    if (!_placements[placement++].Matches(symbol.Instances[j])) return false;
            }
            return true;
        }
    }
}
