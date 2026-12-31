namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    // The editor creates a token for each frame of validated sources. Store
    // neither the document nor its scene in the history. Frame changes advance
    // the render-plan epoch even when we return to that same composition.
    private (object? Key, int Frame) _projectedFrame;
    private readonly record struct ProjectedView(object Key, int Frame, Size Size, int Dpi, int Overscan,
        StageViewState View, int Background, SceneCanvasSettings? Canvas, SceneCompositionMaskPlan Masks,
        Direct2DStageRenderer.DrawingRevision Host, Direct2DStageRenderer.DrawingRevision? Underlay,
        ulong LayerState, ulong UnderlayState, ulong Optics, SymbolFilterPadding Padding, float FilterScale, bool FiltersEnabled);
    private sealed record ProjectedImage(ProjectedView View, Bitmap Image, RenderStats Stats, RenderStats Editable,
        Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>? Sources, ProjectedLayout? Layout,
        FrameClip[] Clips)
    {
        // Identity of these exact pixels. A rebind preserves it, a repaint
        // never does. The GPU history must not keep this bitmap or scene alive.
        internal object UploadKey { get; } = new();
    }

    // A scene mask can change independently of its target. Never retain its
    // scene or assume that a rebuilt composition has the same clip indices.
    internal sealed record FrameClip(bool Host, WeakReference<VectorScene> Mask, int Frame,
        Direct2DStageRenderer.DrawingRevision Revision, ulong Layers, int[] Targets);

    internal FrameClip[]? CaptureFrameClips()
    {
        var clips = SceneCompositionMaskClips;
        if (clips.Count == 0) return [];
        if (UnderlayScene is null || clips.Count > 64 || _shotParallaxMaskTransforms is not null) return null;
        var result = new FrameClip[clips.Count];
        int remaining = 32768;
        for (int i = 0; i < clips.Count; i++)
        {
            var clip = clips[i];
            var mask = clip.MaskScene;
            remaining -= clip.TargetObjectIndices.Count;
            if (remaining < 0 || clip.TargetScene != Scene && clip.TargetScene != UnderlayScene
                || mask.HasObjectDistortions || mask.HasSymbolFilters || !Direct2DStageRenderer.VectorOnly(mask))
                return null;
            result[i] = new(clip.TargetScene == Scene, new(mask), clip.Frame, new(mask),
                GetReference3DLayerRenderState(mask, clip.Frame), clip.TargetObjectIndices.ToArray());
        }
        return result;
    }

    internal bool FrameClipsMatch(FrameClip[]? stored)
    {
        if (stored is not { Length: > 0 }) return SceneCompositionMaskClips.Count == 0;
        if (SceneCompositionMaskClips.Count != stored.Length || _shotParallaxMaskTransforms is not null) return false;
        for (int i = 0; i < stored.Length; i++)
        {
            var prior = stored[i];
            var clip = SceneCompositionMaskClips[i];
            if (clip.Frame != prior.Frame || clip.TargetScene != (prior.Host ? Scene : UnderlayScene)
                || !prior.Mask.TryGetTarget(out var mask) || clip.MaskScene != mask
                || prior.Revision != new Direct2DStageRenderer.DrawingRevision(mask)
                || prior.Layers != GetReference3DLayerRenderState(mask, clip.Frame)
                || !clip.TargetObjectIndices.SetEquals(prior.Targets)) return false;
        }
        return true;
    }

    // Rebuilding an evicted composition generates new layer IDs. Keep the
    // relationships by ordinal so equivalent rebuilds can reuse an image
    // without treating the new IDs as a change to the original document.
    private readonly record struct ProjectedLayer(string Name, DrawingLayerKind Kind, int Parent, int Mask,
        bool Visible, bool Locked, int Opacity, LayerBlendMode Blend, int Color, bool Outline, bool Content, int Key);
    private sealed record ProjectedLayout(ProjectedLayer[] Layers, List<(int Layer, SymbolFilters Filters)> Filters,
        KeyValuePair<int, (int Start, int Count)>[] Ranges)
    {
        internal static ProjectedLayout? Capture(VectorScene? art, SceneCompositionResult? composition, int frame)
        {
            if (art is null || composition is null || art.LayerCount > 4096 || composition.HostLayerRanges.Count > 4096)
                return null;
            var ids = new Dictionary<string, int>(art.LayerCount, StringComparer.Ordinal);
            for (int i = 0; i < art.LayerCount; i++)
                if (!ids.TryAdd(art.LayerIds[i], i)) return null;
            int Resolve(string id) => string.IsNullOrEmpty(id) ? -1 : ids.GetValueOrDefault(id, -2);
            var layers = new ProjectedLayer[art.LayerCount];
            var effects = new List<(int, SymbolFilters)>();
            for (int i = 0; i < layers.Length; i++)
            {
                var parent = Resolve(art.LayerParentIds[i]);
                var mask = Resolve(art.LayerMaskIds[i]);
                if (parent == -2 || mask == -2) return null;
                var exposure = art.Timeline.EvaluateTargetExposure(art.LayerIds[i], frame);
                layers[i] = new(art.LayerNames[i], art.LayerKinds[i], parent, mask, art.LayerVisible[i],
                    art.LayerLocked[i], BitConverter.SingleToInt32Bits(art.LayerOpacity[i]), art.LayerBlendModes[i],
                    art.LayerColorArgb[i], art.LayerOutline[i], exposure.HasContent, exposure.SourceKeyframeFrame);
                if (art.GetLayerSymbolFilters(i) is { HasEnabled: true } filters)
                {
                    if (effects.Count >= 256) return null;
                    effects.Add((i, filters));
                }
            }
            return new(layers, effects, composition.HostLayerRanges.ToArray());
        }

        internal bool Matches(ProjectedLayout other) => Layers.AsSpan().SequenceEqual(other.Layers)
            && Filters.SequenceEqual(other.Filters) && Ranges.SequenceEqual(other.Ranges);
    }

    private bool MatchesRebuiltProjection(ProjectedImage stored, ProjectedView view)
    {
        // The frame token, host, revisions, camera and complete filter layout
        // still have to match. Never equate unrelated frames by structure alone.
        if (stored.Layout is not { } layout || stored.View.Key != view.Key
            || (stored.View with { Masks = view.Masks, UnderlayState = view.UnderlayState }) != view)
            return false;
        var old = stored.View.Masks;
        return Equal(old.ClipsByLayer, view.Masks.ClipsByLayer)
            && Equal(old.ContentsByMaskLayer, view.Masks.ContentsByMaskLayer)
            && Equal(old.ContainersByLayer, view.Masks.ContainersByLayer)
            && ProjectedLayout.Capture(UnderlayScene, SceneCompositionResult, Frame) is { } current
            && layout.Matches(current);

        static bool Equal(IReadOnlyDictionary<int, IReadOnlyList<int>> a, IReadOnlyDictionary<int, IReadOnlyList<int>> b)
        {
            if (a.Count != b.Count) return false;
            foreach (var (index, layers) in a)
                if (!b.TryGetValue(index, out var other) || !layers.SequenceEqual(other)) return false;
            return true;
        }
    }
    private readonly List<ProjectedImage> _projectedHistory = [];
    private ProjectedImage? _currentProjection;

    private void ClearProjectedHistory()
    {
        // The current image is owned by _gdiBaseFrameBitmap.
        _currentProjection = null;
        if (_projectedHistory is null) return;
        foreach (var frame in _projectedHistory) frame.Image.Dispose();
        _projectedHistory.Clear();
    }

    private void ParkProjectedFrame()
    {
        if (_currentProjection is { } current && !_gdiBaseFrameBorrowed
            && current.View.Size == ClientSize && ReferenceEquals(current.Image, _gdiBaseFrameBitmap))
        {
            _projectedHistory.Add(current);
            _gdiBaseFrameBitmap = null;
        }
        _currentProjection = null;
    }

    private void ReleaseSoftwareFrameAfterDirectDraw()
    {
        // A single timeline can alternate between software-only effects and
        // GPU frames. Keep immutable images, never the active blit state.
        if ((_currentProjection is not null || _projectedHistory.Count != 0)
            && CachedDrawingFrame.Key is not null && CachedDrawingFrame.Frame == Frame
            && NavigationPreviewEnabled && !PlaybackActive && !Reference3DPlaybackActive
            && !VectorPreviewActive && !HasDistortPreview && !SelectionDragPreviewActive
            && !SelectionMoveFeedbackActive && !SelectionFillDragFrontActive && DragPreviewScene is null
            && InstanceMovePreviewObjects is null && !_gdiBaseFrameBorrowed)
        {
            ParkProjectedFrame();
            ResetGdiBaseFrame();
        }
        else ClearGdiBaseFrameCache();
    }

    private ProjectedView? GetProjectedView(int overscan)
    {
        var underlay = UnderlayScene;
        var binding = underlay is null ? _projectedFrame : CachedDrawingFrame;
        // A committed software warp disables overscan. Its complete result
        // can still be replayed at exactly the same camera. Never publish
        // captured pointer feedback, a pending native bake or a zoom preview.
        var softwareWarp = underlay is not null && overscan == 0 && HasSoftwareDistortionForCurrentFrame();
        if (binding.Key is not { } key || binding.Frame != Frame
            || ReferenceCameraTransitionActive || !NavigationPreviewEnabled
            || _gdiBaseFrameBorrowed || underlay is null && _pendingDistortBake is not null
            || Reference3DPlaybackActive || PlaybackActive || ReferenceNavigationRecording || SmoothZoomActive
            || RenderingCanvasOutput || RenderingPlanarShot || ShotWorkspacePreviewActive || _offscreenCaptureInProgress
            || HeightResizeCapacity != 0 || SymbolEditingReference is not null || CanvasEnvironment is not null
            || CanvasPresentation?.Image is not null || CanvasPresentation?.SurfaceScene is not null
            || BlockChunkGrid is not null || BlockChunkEditing || BlockChunkDragActive
            || VectorPreviewActive && (!softwareWarp || VectorTransformPreviewActive || VectorZoomFrame)
            || HasDistortPreview || _editingTextScene is not null || _reference3DOpticalInteractionPreviewActive
            || SelectionMoveFeedbackActive || SelectionFillDragFrontActive || SelectionDragPreviewActive
            || FillEdgeBezierPointerEditing || InstanceMovePreviewObjects is not null || DragPreviewScene is not null
            || OnionSkinScene is not null || underlay is null && SceneCompositionMaskClips.Count != 0
            || SceneCompositionResult is not { CompositeBitmaps.Count: 0 } composition
            || (Width + 2L * overscan) * (Height + 2L * overscan) * 8 > Direct2DStageRenderer.DrawingFrameBudget) return null;
        if (underlay is null)
        {
            if (!UsesSpatialFrontProjection || !Scene.RequiresIsolatedLayerCompositing) return null;
        }
        else if (RendersReferenceProjection || UsesReferenceProjection || !IsUnderlayHostScene(Scene)
            || !ReferenceEquals(underlay, SceneCompositionResultScene)
            || !ReferenceEquals(composition.HostLayerRanges, UnderlayHostLayerRanges)
            || !underlay.RequiresIsolatedLayerCompositing && !softwareWarp || Capture || DistortRasterInteractivePreview)
            return null;

        // Committed envelopes belong to this immutable composition's geometry.
        // The derived mask plan is read-only. External clips are checked
        // separately against their live drawing, frame and target indices.
        var state = CreateReference3DBaseFrameRenderState();
        // A zoom-out may retain a larger scratch surface. Even for identical
        // cameras its integer offset changes GDI+ gradient rounding, so compare
        // the actual retained layout and filter scale before restoring pixels.
        var compositor = softwareWarp && !Scene.RequiresIsolatedLayerCompositing
            && !underlay!.RequiresIsolatedLayerCompositing ? null : LayerCompositor(overscan);
        return new(key, Frame, ClientSize, DeviceDpi, overscan, CaptureViewState(), BackColor.ToArgb(),
            CanvasPresentation?.Settings, composition.LayerMasks, new(Scene),
            underlay is null ? null : new Direct2DStageRenderer.DrawingRevision(underlay),
            state.Editable.LayerRenderState, state.Underlay.LayerRenderState, state.OpticsState,
            compositor?.Padding ?? default, compositor?.FilterPixelScale ?? 0, compositor?.FiltersEnabled ?? false);
    }

    private void StoreProjectedFrame(ProjectedView view, RenderStats editable)
    {
        if (LastStats.TileLod || editable.TileLod) return;
        Dictionary<string, (BitmapImageRasterKey, BitmapSampling)>? sources;
        if (view.Underlay is null)
        {
            sources = Direct2DStageRenderer.GetShotWorkspaceBitmapSources(this);
            if (sources is null) return;
        }
        else if (LastStats.DrawnObjects != LastStats.VisibleObjects
            || !Direct2DStageRenderer.TryCaptureDrawingSources(this, out sources)) return;
        if (CaptureFrameClips() is not { } clips) return;
        _currentProjection = new(view, _gdiBaseFrameBitmap!, LastStats, editable, sources,
            ProjectedLayout.Capture(UnderlayScene, SceneCompositionResult, Frame), clips);
    }

    private bool SwitchProjectedFrame(ProjectedView? requested)
    {
        if (requested is not { } view)
        {
            _currentProjection = null;
            return false;
        }
        ProjectedImage? found = null;
        for (int i = _projectedHistory.Count - 1; i >= 0; i--)
        {
            var item = _projectedHistory[i];
            if (item.View != view && !MatchesRebuiltProjection(item, view)) continue;
            _projectedHistory.RemoveAt(i);
            if (FrameClipsMatch(item.Clips)
                && (item.Sources is null || Direct2DStageRenderer.ShotBitmapSourcesMatch(this, item.Sources)))
            {
                found = item.View == view ? item : item with { View = view };
                break;
            }
            item.Image.Dispose();
        }

        // Swap ownership instead of copying a viewport on every wheel tick.
        // The active frame and history together fit in eight images / 64 MiB.
        ParkProjectedFrame();
        // A frame containing only paths can have a larger panning margin
        // than the adjacent frame with bitmaps. Count actual allocations.
        long bytes = (Width + 2L * view.Overscan) * (Height + 2L * view.Overscan) * 4;
        foreach (var item in _projectedHistory) bytes += 4L * item.Image.Width * item.Image.Height;
        while (_projectedHistory.Count >= 8 || bytes > Direct2DStageRenderer.DrawingFrameBudget)
        {
            var old = _projectedHistory[0].Image;
            bytes -= 4L * old.Width * old.Height;
            old.Dispose();
            _projectedHistory.RemoveAt(0);
        }
        if (found is null) return false;
        _gdiBaseFrameBitmap?.Dispose();
        _gdiBaseFrameBitmap = found.Image;
        _gdiBaseFrameSize = view.Size;
        _gdiBaseFrameOverscan = view.Overscan;
        _currentProjection = found;
        LastStats = found.Stats;
        StoreGdiBaseFrame(found.Editable);
        return true;
    }
}
