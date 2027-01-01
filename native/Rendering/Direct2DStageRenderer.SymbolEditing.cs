using System.Drawing.Imaging;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private ID2D1Bitmap? _symbolEditingReference;
    private Bitmap? _symbolEditingReferenceSource;
    private ID2D1Bitmap1? _mirroredSymbolReferenceTarget;
    private StageControl.SymbolEditReference? _cachedParent;
    private (Matrix3x2 View, int Background, bool Preview, long Scene, long? Underlay) _cachedParentView;
    private SceneRenderOrderBuffer _symbolReferenceOrder = new();
    private SceneRenderOrderBuffer _symbolReferenceUnderlayOrder = new();
    private StageControl? _compositedSymbolReference;
    private bool _zoomingSymbolReference;
    private readonly Dictionary<VectorScene, CompositionMaskGeometries> _symbolReferenceMasks = new();
    internal bool LastSymbolReferenceDrawnLive { get; private set; }

    private CompositionMaskGeometries? GetSymbolReferenceMasks(StageControl stage, VectorScene scene,
        SceneCompositionMaskPlan? plan)
    {
        if (plan is null) return null;
        if (!_symbolReferenceMasks.TryGetValue(scene, out var masks))
        {
            masks = new CompositionMaskGeometries(this, stage, scene, plan);
            _symbolReferenceMasks.Add(scene, masks);
        }
        return masks;
    }

    internal void ClearSymbolEditingReference()
    {
        _symbolEditingReference?.Dispose();
        _symbolEditingReference = null;
        _symbolEditingReferenceSource = null;
        _mirroredSymbolReferenceTarget?.Dispose();
        _mirroredSymbolReferenceTarget = null;
        _cachedParent = null;
        LastSymbolReferenceDrawnLive = false;
        ClearBaseFrameCache();
    }

    private StageControl? PrepareSymbolReferenceForDraw(StageControl stage, out bool useMesh, out bool mirrored)
    {
        useMesh = false;
        mirrored = false;
        if (_target is not ID2D1DeviceContext || stage.ShotWorkspacePreviewActive || _capturingShotPreview
            || stage.SymbolEditingReferenceOpacity <= 0f
            || stage.PrepareLiveSymbolReference(out mirrored) is not { } parent) return null;

        var child = parent.UnderlayScene;
        var composed = NeedsComposition(parent.Scene) || child is not null && NeedsComposition(child);
        if (composed && CanReplaySymbolParent(stage, parent)) return parent;
        var planar = composed && SupportsComposition(parent, parent.Scene)
            && (child is null || SupportsComposition(parent, child));
        if (planar && (child is not { ObjectCount: >= 512, HasOnlyColorTransforms: true }
            || parent.CompositionMasksFor(child) is not null))
            return parent;

        // A filtered Flash parent can use the same validated mesh as the scene
        // editor. Never take a mesh from the editable foreground or split a
        // backdrop-dependent blend. Unsupported stacks keep the software path.
        var fallback = composed && !planar ? null : parent;
        if (!stage.NavigationPreviewEnabled || _vectorTree is not null || _meshFrame || _filteredPreviewLayer >= 0
            || child is null || HasLiveBlendGroup(child)
            || Array.IndexOf(child.ShapeKind, ShapeKind.Bitmap, 0, child.ObjectCount) >= 0
            || !composed && (_drawPlanarColorGroups || parent.Scene.ObjectCount + child.ObjectCount < 128))
            return fallback;
        (_underlayRenderOrder, _symbolReferenceUnderlayOrder) = (_symbolReferenceUnderlayOrder, _underlayRenderOrder);
        try
        {
            _compositedSymbolReference = planar ? parent : null;
            useMesh = PrepareFilteredRange(parent, meshOnly: true);
            return useMesh ? parent : fallback;
        }
        finally
        {
            // The parent's mesh is consumed only inside DrawSymbolEditingReference.
            // In particular, collect the editable symbol's own nested layers normally.
            _compositedSymbolReference = null;
            _meshFrame = false;
            _vectorTree = null;
            (_underlayRenderOrder, _symbolReferenceUnderlayOrder) = (_symbolReferenceUnderlayOrder, _underlayRenderOrder);
        }
    }

    private static bool NeedsComposition(VectorScene scene) => scene.RequiresIsolatedLayerCompositing
        || scene.LayerOpacity.Any(opacity => opacity != 1f);

    private static bool SupportsComposition(StageControl parent, VectorScene scene)
    {
        var masks = parent.CompositionMasksFor(scene);
        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            var filters = scene.GetLayerSymbolFilters(layer);
            if (scene.LayerBlendModes[layer] is not (LayerBlendMode.Normal or LayerBlendMode.Isolate)
                || (filters with { ColorTransform = default, FlashFilters = null }).HasEnabled
                || masks is null && (scene.GetLayerKind(layer) == DrawingLayerKind.Mask || scene.TryGetMaskLayerIndex(layer, out _)))
                return false;
            if (filters.FlashFilters is not { } adjustments) continue;
            for (var i = 0; i < adjustments.Count; i++)
                if (adjustments[i].Enabled && adjustments[i].Kind != SymbolFlashFilterKind.AdjustColor)
                    return false;
        }
        return true;
    }

    private void DrawSymbolEditingReference(StageControl stage, StageControl? parent, bool useMesh, bool mirrored)
    {
        LastSymbolReferenceDrawnLive = false;
        if (_target is null || stage.SymbolEditingReference is null) return;
        var background = ToD2D(stage.BackColor);
        _target.Clear(in background);
        var opacity = stage.SymbolEditingReferenceOpacity;
        if (opacity <= 0f) return;
        if (parent is not null)
        {
            var foregroundMesh = _meshFrame;
            var foregroundTree = _vectorTree;
            var foregroundFilter = _filteredPreviewLayer;
            var foregroundColorGroups = _drawPlanarColorGroups;
            _meshFrame = useMesh;
            _vectorTree = null;
            _filteredPreviewLayer = -1;
            var composed = NeedsComposition(parent.Scene)
                || parent.UnderlayScene is { } underlay && NeedsComposition(underlay);
            _drawPlanarColorGroups = composed && !useMesh;
            _compositedSymbolReference = composed ? parent : null;
            try
            {
                if (mirrored || composed) DrawIsolatedSymbolEditingReference(stage, parent, opacity, mirrored);
                else DrawLiveSymbolEditingReference(parent, opacity);
                LastSymbolReferenceDrawnLive = true;
            }
            finally
            {
                foreach (var masks in _symbolReferenceMasks.Values) masks.Dispose();
                _symbolReferenceMasks.Clear();
                _meshFrame = foregroundMesh;
                _vectorTree = foregroundTree;
                _filteredPreviewLayer = foregroundFilter;
                _drawPlanarColorGroups = foregroundColorGroups;
                _compositedSymbolReference = null;
                _zoomingSymbolReference = false;
            }
            return;
        }
        if (stage.GetSymbolEditingReferenceRaster(out var transform, allowDeferred: true) is not { } image) return;
        if (!ReferenceEquals(_symbolEditingReferenceSource, image))
        {
            ClearSymbolEditingReference();
            var data = image.LockBits(new Rectangle(0, 0, image.Width, image.Height),
                ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                _symbolEditingReference = _target.CreateBitmap(new SizeI(image.Width, image.Height),
                    data.Scan0, checked((uint)data.Stride), new BitmapProperties(
                        new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                            Vortice.DCommon.AlphaMode.Premultiplied), 96, 96));
                _symbolEditingReferenceSource = image;
            }
            finally { image.UnlockBits(data); }
        }
        var previous = _target.Transform;
        try
        {
            _target.Transform = transform;
            _target.DrawBitmap(_symbolEditingReference!, opacity, BitmapInterpolationMode.Linear);
        }
        finally { _target.Transform = previous; }
    }

    private bool CanReplaySymbolParent(StageControl stage, StageControl parent) =>
        ReferenceEquals(_cachedParent, stage.SymbolEditingReference)
        && _mirroredSymbolReferenceTarget?.PixelSize == _targetSize
        && _cachedParentView == (stage.GetSymbolEditingScreenTransform(), stage.BackColor.ToArgb(), stage.NavigationPreviewEnabled,
            parent.Scene.SummaryRevision, parent.UnderlayScene?.SummaryRevision);

    private void DrawIsolatedSymbolEditingReference(StageControl stage, StageControl parent, float opacity, bool mirrored)
    {
        var context = (ID2D1DeviceContext)_target!;
        var image = _mirroredSymbolReferenceTarget;
        if (image is null || image.PixelSize != _targetSize)
        {
            image?.Dispose();
            _cachedParent = null;
            _mirroredSymbolReferenceTarget = null;
            image = context.CreateBitmap(_targetSize, IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                    Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
            _mirroredSymbolReferenceTarget = image;
        }
        using var destination = context.Target;
        var previous = context.Transform;
        try
        {
            // The captured parent is frozen during child edits. Keep the full-resolution
            // composite only at its exact camera. The veil is applied on presentation.
            if (!CanReplaySymbolParent(stage, parent))
            {
                var view = stage.GetSymbolEditingScreenTransform();
                _zoomingSymbolReference = ReferenceEquals(_cachedParent, stage.SymbolEditingReference)
                    && (_cachedParentView.View.M11 != view.M11 || _cachedParentView.View.M12 != view.M12);
                _cachedParent = null;
                context.Target = image;
                context.Clear(new Color4(0, 0, 0, 0));
                DrawLiveSymbolEditingReference(parent, 1f);
                context.Target = destination;
                _cachedParentView = (view, stage.BackColor.ToArgb(), stage.NavigationPreviewEnabled,
                    parent.Scene.SummaryRevision, parent.UnderlayScene?.SummaryRevision);
                _cachedParent = stage.SymbolEditingReference;
            }
            if (mirrored) context.Transform = new Matrix3x2(-1, 0, 0, 1, _targetSize.Width, 0);
            ((ID2D1RenderTarget)context).DrawBitmap(image, opacity, BitmapInterpolationMode.NearestNeighbor);
        }
        finally
        {
            context.Target = destination;
            context.Transform = previous;
        }
    }

    private void DrawLiveSymbolEditingReference(StageControl parent, float opacity)
    {
        // Use the parent's frame and layer ordering with the current editor camera.
        // Apply the veil to the complete result, so overlaps retain their original alpha.
        var host = parent.Scene;
        var previousDrawn = _underlayDrawnObjects;
        var previousLimit = _underlayDrawLimit;
        (_renderOrder, _symbolReferenceOrder) = (_symbolReferenceOrder, _renderOrder);
        (_underlayRenderOrder, _symbolReferenceUnderlayOrder) = (_symbolReferenceUnderlayOrder, _underlayRenderOrder);
        try
        {
            if (opacity == 1f) DrawArtwork();
            else DrawSelectionMoveOpacity(opacity, null, DrawArtwork);

            void DrawArtwork()
            {
                DrawGrid(parent);
                DrawCanvasBackground(parent);
                if (parent.UnderlayScene is { } underlay)
                {
                    if (parent.HasLayeredUnderlay)
                    {
                        if (!_meshFrame)
                            _underlayRenderOrder.Collect(underlay, parent.VisibleWorldBounds(), parent.Frame);
                        _underlayDrawLimit = int.MaxValue;
                    }
                    else
                    {
                        parent.Scene = underlay;
                        DrawObjects(parent, int.MaxValue);
                        parent.Scene = host;
                    }
                }
                DrawObjects(parent, int.MaxValue);
            }
        }
        finally
        {
            parent.Scene = host;
            (_renderOrder, _symbolReferenceOrder) = (_symbolReferenceOrder, _renderOrder);
            (_underlayRenderOrder, _symbolReferenceUnderlayOrder) = (_symbolReferenceUnderlayOrder, _underlayRenderOrder);
            _underlayDrawnObjects = previousDrawn;
            _underlayDrawLimit = previousLimit;
        }
    }
}
