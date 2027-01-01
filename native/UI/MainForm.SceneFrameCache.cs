namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private const int MaximumSceneFrameCompositions = 8;
    private const long MaximumSceneFrameCompositionAtoms = 1_000_000;
    private readonly List<SceneFrameComposition> _sceneFrameCompositions = [];
    private UnderlaySources? _drawingImageSources;
    private object? _transientDrawingKey;

    private void ClearSceneFrameCompositions()
    {
        _sceneFrameCompositions.Clear();
        _drawingImageSources = null;
        _transientDrawingKey = null;
    }

    private sealed record SceneFrameComposition(int Frame, VectorScene Scene,
        SceneCompositionResult Composition, long GeometryRevision, long SummaryRevision,
        long ActiveContent, long Presentation, UnderlaySources? Sources)
    {
        // A renderer may retain the token, but never the document or its placements.
        internal readonly object ImageKey = Sources?.ImageKeyFor(Frame) ?? new();
    }

    private void BindSceneDrawingUnderlay(bool requestPaint)
    {
        var current = _sceneFrameCompositions.Count == 0 ? null : _sceneFrameCompositions[^1];
        if (!_playing && _transientDrawingKey is { } key)
            _stage.BindCachedDrawingUnderlay(_sceneEditStage, _sceneCompositionResult, key, _frame, requestPaint);
        else if (!_playing && current is { Sources: not null } && current.Frame == _frame
            && ReferenceEquals(current.Scene, _sceneEditStage)
            && ReferenceEquals(current.Composition, _sceneCompositionResult))
            _stage.BindCachedDrawingUnderlay(_sceneEditStage, _sceneCompositionResult, current.ImageKey, _frame, requestPaint);
        else
            _stage.BindUnderlayScene(_sceneEditStage, _sceneCompositionResult.HostLayerRanges);
    }

    private bool CanCacheDrawingUnderlay(SceneDefinition? definition) =>
        definition is { BlockGrid: null, Instances.Count: > 0 }
        && IsSceneDrawingContext() && ShouldUseSceneDrawingSurface(definition)
        && !_postWorkspace && !_stage.ShotWorkspacePreviewActive;

    private bool PrepareSceneFrameCompositionCache(SceneDefinition? definition, bool preserveWorkspaceFrames,
        bool rebindWorkspace)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var enabled = !_playing && IsSceneCompositionContext();
        var underlay = enabled && CanCacheDrawingUnderlay(definition);
        // A drawing/scene round trip discards viewport bitmaps, but even a
        // one-frame import can reuse its derived geometry after source checks.
        var rebindUnderlay = rebindWorkspace && underlay && _sceneCompositionCacheFrame == _frame;
        // A drawing snapshot already checks the identity of every symbol (its
        // Scene is read-only), both geometry revisions, and all placements.
        // Keep the separate host / mask checks without scanning the symbols twice.
        var discardFrames = !enabled || (!preserveWorkspaceFrames && !rebindUnderlay);
        if (!discardFrames)
        {
            var sources = _drawingImageSources;
            if ((_sceneFrameCompositions.Count > 0 || sources is not null) && underlay != (sources is not null))
                discardFrames = true;
            else if (sources is not null)
                discardFrames = !SceneCompositionHostMatches(definition) || !sources.Matches(definition!, _drawingObjects);
            else
                discardFrames = !SceneCompositionSourcesMatch(definition, allowDrawingUnderlay: underlay);
        }
        var transient = _transientDrawingKey is not null;
        _transientDrawingKey = null;
        if (discardFrames) ClearSceneFrameCompositions();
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
            cached.Sources?.ImageKeyFor(_frame, cached.ImageKey);
            _sceneFrameCompositions.RemoveAt(cachedIndex);
            _sceneFrameCompositions.Add(cached);
            BindDerivedSceneFrame(cached.Scene);
            _sceneCompositionResult = cached.Composition;
            _sceneCompositionCacheFrame = _frame;
            return true;
        }

        if (underlay && !discardFrames && TryBindPreparedUnderlay(definition!)) return true;

        // Cached scenes are immutable derived frames. Build the next frame in
        // a fresh destination so its geometry and mask plan retain identity.
        if (transient && !discardFrames
            || _sceneFrameCompositions.Any(entry => ReferenceEquals(entry.Scene, _sceneEditStage))
            || _preparedWorkspaceFrames.Values.Any(entry => ReferenceEquals(entry.Scene, _sceneEditStage)))
            BindDerivedSceneFrame(underlay ? VectorScene.CreateForImport() : new VectorScene());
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
        if (_playing || definition is null || !IsSceneCompositionContext()) return;
        UnderlaySources? sources = null;
        if (IsSceneDrawingContext())
        {
            if (!CanCacheDrawingUnderlay(definition)) return;
            // Build can synchronize source timelines. Never associate a previous
            // frame with a newer set of source revisions.
            sources = _drawingImageSources;
            if (sources?.Matches(definition, _drawingObjects) != true)
            {
                ClearSceneFrameCompositions();
                sources = _drawingImageSources = UnderlaySources.Capture(definition, _drawingObjects);
                if (sources is null) return;
            }
        }
        _sceneFrameCompositions.RemoveAll(entry => entry.Frame == _frame);
        if (_sceneEditStage.VirtualAtomCount > MaximumSceneFrameCompositionAtoms)
        {
            // Keep the live editable scene only. Do not retain oversized
            // geometry when leaving it, even when its pixels fit on the GPU.
            _transientDrawingKey = sources?.ImageKeyFor(_frame);
            return;
        }
        var atoms = _sceneEditStage.VirtualAtomCount + _sceneFrameCompositions.Sum(entry => entry.Scene.VirtualAtomCount);
        // A short looping sheet that is just over budget would evict the next
        // frame on every seek. Prefer retaining its more expensive geometry.
        // On long timelines use the same policy for a recently revisited
        // range. New exposures still use LRU so old art cannot pin the cache.
        if (atoms > MaximumSceneFrameCompositionAtoms && sources is not null
            && (definition.FrameCount <= MaximumSceneFrameCompositions || sources.HasRecentImage(_frame)))
        {
            long remaining = MaximumSceneFrameCompositionAtoms;
            // Equal-cost exposures otherwise evict each other on every
            // loop. Protect existing ties as well as heavier compositions.
            foreach (var entry in _sceneFrameCompositions)
            {
                var weight = entry.Scene.VirtualAtomCount;
                if (weight >= _sceneEditStage.VirtualAtomCount) remaining -= weight;
            }
            if (remaining < _sceneEditStage.VirtualAtomCount)
            {
                _transientDrawingKey = sources.ImageKeyFor(_frame);
                return;
            }
            while (atoms > MaximumSceneFrameCompositionAtoms)
            {
                var smallest = _sceneFrameCompositions.MinBy(entry => entry.Scene.VirtualAtomCount)!;
                atoms -= smallest.Scene.VirtualAtomCount;
                _sceneFrameCompositions.Remove(smallest);
            }
        }
        while (_sceneFrameCompositions.Count >= MaximumSceneFrameCompositions || atoms > MaximumSceneFrameCompositionAtoms)
        {
            atoms -= _sceneFrameCompositions[0].Scene.VirtualAtomCount;
            _sceneFrameCompositions.RemoveAt(0);
        }
        _sceneFrameCompositions.Add(new(_frame, _sceneEditStage, _sceneCompositionResult,
            _sceneEditStage.GeometryRevision, _sceneEditStage.SummaryRevision,
            _sceneEditStage.ActiveContentRevision, _sceneEditStage.LayerPresentationRevision, sources));
    }
}
