namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private const int MaximumSceneFrameCompositions = 8;
    private const long MaximumSceneFrameCompositionAtoms = 1_000_000;
    private readonly List<SceneFrameComposition> _sceneFrameCompositions = [];

    private sealed record SceneFrameComposition(int Frame, VectorScene Scene,
        SceneCompositionResult Composition, long GeometryRevision, long SummaryRevision,
        long ActiveContent, long Presentation, UnderlaySources? Sources);

    private bool CanCacheDrawingUnderlay(SceneDefinition? definition) =>
        definition is { BlockGrid: null, Instances.Count: > 0 }
        && IsSceneDrawingContext() && ShouldUseSceneDrawingSurface(definition)
        && !_postWorkspace && !_stage.ShotWorkspacePreviewActive;

    private bool PrepareSceneFrameCompositionCache(SceneDefinition? definition, bool preserveWorkspaceFrames,
        bool rebindWorkspace)
    {
        var enabled = !_playing && IsSceneCompositionContext();
        var underlay = enabled && CanCacheDrawingUnderlay(definition);
        // A drawing/scene round trip discards viewport bitmaps, but even a
        // one-frame import can reuse its derived geometry after source checks.
        var rebindUnderlay = rebindWorkspace && underlay && _sceneCompositionCacheFrame == _frame;
        var discardFrames = !enabled || (!preserveWorkspaceFrames && !rebindUnderlay)
            || !SceneCompositionSourcesMatch(definition, allowDrawingUnderlay: underlay)
            || _sceneFrameCompositions.Count > 0 && (underlay
                ? _sceneFrameCompositions[0].Sources?.Matches(definition!, _drawingObjects) != true
                : _sceneFrameCompositions[0].Sources is not null);
        if (discardFrames) _sceneFrameCompositions.Clear();
        if (discardFrames || !preserveWorkspaceFrames) ClearPreparedWorkspaceFrames();
        if (!enabled) return false;
        // Workspace bitmaps contain the host artwork too. An editable host must
        // always retain its live scene, even when the derived underlay is cached.
        if (!IsSceneDrawingContext() && TryBindPreparedWorkspaceFrame()) return true;

        var cachedIndex = _sceneFrameCompositions.FindIndex(entry => entry.Frame == _frame
            && entry.Scene.GeometryRevision == entry.GeometryRevision
            && entry.Scene.SummaryRevision == entry.SummaryRevision
            && entry.Scene.ActiveContentRevision == entry.ActiveContent
            && entry.Scene.LayerPresentationRevision == entry.Presentation);
        if (cachedIndex >= 0)
        {
            var cached = _sceneFrameCompositions[cachedIndex];
            _sceneFrameCompositions.RemoveAt(cachedIndex);
            _sceneFrameCompositions.Add(cached);
            BindDerivedSceneFrame(cached.Scene);
            _sceneCompositionResult = cached.Composition;
            _sceneCompositionCacheFrame = _frame;
            return true;
        }

        // Cached scenes are immutable derived frames. Build the next frame in
        // a fresh destination so its geometry and mask plan retain identity.
        if (_sceneFrameCompositions.Any(entry => ReferenceEquals(entry.Scene, _sceneEditStage))
            || _preparedWorkspaceFrames.Values.Any(entry => ReferenceEquals(entry.Scene, _sceneEditStage)))
            BindDerivedSceneFrame(new VectorScene());
        return false;
    }

    private void BindDerivedSceneFrame(VectorScene scene)
    {
        if (ReferenceEquals(_sceneEditStage, scene)) return;
        var previous = _sceneEditStage;
        _sceneEditStage = scene;
        if (!ReferenceEquals(_scene, previous)) return;
        _scene = scene;
        // This is a frame change in the same editing context, like playback's
        // immutable scene handoff. BindScene would reset camera/selection state
        // and discard the separately validated workspace frame cache.
        _stage.Scene = scene;
        _libraryVaultPanel.BindScene(scene, () => _selectedObject);
    }

    private void StoreSceneFrameCompositionCache(SceneDefinition? definition)
    {
        if (_playing || definition is null || !IsSceneCompositionContext()
            || _sceneEditStage.VirtualAtomCount > MaximumSceneFrameCompositionAtoms) return;
        UnderlaySources? sources = null;
        if (IsSceneDrawingContext())
        {
            if (!CanCacheDrawingUnderlay(definition)) return;
            // Build can synchronize source timelines. Never associate a previous
            // frame with a newer set of source revisions.
            sources = _sceneFrameCompositions.FirstOrDefault()?.Sources;
            if (sources?.Matches(definition, _drawingObjects) != true)
            {
                _sceneFrameCompositions.Clear();
                sources = UnderlaySources.Capture(definition, _drawingObjects);
                if (sources is null) return;
            }
        }
        _sceneFrameCompositions.RemoveAll(entry => entry.Frame == _frame);
        while (_sceneFrameCompositions.Count > 0
            && (_sceneFrameCompositions.Count >= MaximumSceneFrameCompositions
                || _sceneFrameCompositions.Sum(entry => entry.Scene.VirtualAtomCount)
                    + _sceneEditStage.VirtualAtomCount > MaximumSceneFrameCompositionAtoms))
            _sceneFrameCompositions.RemoveAt(0);
        _sceneFrameCompositions.Add(new(_frame, _sceneEditStage, _sceneCompositionResult,
            _sceneEditStage.GeometryRevision, _sceneEditStage.SummaryRevision,
            _sceneEditStage.ActiveContentRevision, _sceneEditStage.LayerPresentationRevision, sources));
    }
}
