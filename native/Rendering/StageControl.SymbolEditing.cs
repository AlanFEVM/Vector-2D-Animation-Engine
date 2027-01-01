using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal sealed record SymbolEditReference(
        VectorScene Scene, VectorScene? Underlay, SceneCompositionResult? Composition,
        VectorScene? CompositionScene, SceneCompositionResult? UnderlayComposition,
        IReadOnlyDictionary<int, (int Start, int Count)>? UnderlayRanges,
        SceneCompositionMaskClip[] MaskClips, SceneCanvasPresentation? Canvas,
        SceneDefinition? ReferenceScene, bool Projected, float GridOpacity, WorldGridType GridType,
        int Frame, Matrix3x2 ParentToLocal);

    internal SymbolEditReference? SymbolEditingReference { get; private set; }
    private StageControl? _symbolReferenceStage;
    private Bitmap? _symbolReferenceBitmap;
    private Bitmap? _symbolReferenceGdiTint;
    private int _symbolReferenceGdiTintAlpha;
    private SymbolReferenceView? _symbolReferenceView;
    private Matrix3x2 _symbolReferenceBitmapToScreen;
    private Matrix3x2 _symbolReferenceRasterToParent;
    private long _symbolReferenceNavigationSettleDeadline;
    private bool _symbolReferenceAwaitingSharpRaster;
    private SymbolReferenceRasterJob? _symbolReferenceRasterJob;
    private SymbolReferenceRasterSource? _symbolReferenceRasterSource;
    private System.Windows.Forms.Timer? _symbolReferenceRasterTimer;
    private SymbolReferenceView? _failedSymbolReferenceView;
    private readonly record struct SymbolReferenceView(Size Size, Matrix3x2 View, int Background);
    private readonly record struct SymbolReferenceRasterPlan(Size Size, Vector2 Center, float Rotation,
        float Scale, Matrix3x2 ToParent, Matrix3x2 ToScreen);
    private sealed record SymbolReferenceRasterJob(SymbolEditReference Reference, SymbolReferenceView View,
        SymbolReferenceRasterPlan Plan, Task<Bitmap?> Raster);
    private sealed record SymbolReferenceRasterSource(VectorSceneSnapshot Scene, VectorSceneSnapshot? Underlay,
        (SceneCompositionMaskClip Clip, VectorSceneSnapshot Scene)[] Masks,
        Dictionary<string, (BitmapImageRaster? Raster, BitmapSampling Sampling)> Images);
    private int _symbolEditingVeilOpacityPercent = ApplicationSettings.DefaultSymbolEditingVeilOpacityPercent;

    internal int SymbolEditingVeilOpacityPercent
    {
        get => _symbolEditingVeilOpacityPercent;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (_symbolEditingVeilOpacityPercent == value) return;
            _symbolEditingVeilOpacityPercent = value;
            RequestSymbolReferenceFrame();
        }
    }

    internal int SymbolEditingVeilAlpha => (SymbolEditingVeilOpacityPercent * 255 + 50) / 100;
    internal float SymbolEditingReferenceOpacity => (255 - SymbolEditingVeilAlpha) / 255f;

    internal void SetSymbolEditingReference(SymbolEditReference? reference)
    {
        if (ReferenceEquals(SymbolEditingReference, reference)) return;
        SymbolEditingReference = reference;
        ClearSymbolEditingReferenceRaster();
        if (_symbolReferenceStage is { } stage)
        {
            // Drop bindings to the previous session even when the new reference is hidden.
            stage.BindScene(new VectorScene());
            stage.SetCanvasPresentation(null);
            stage.ConfigureReferenceView(null);
            stage.SetSceneCompositionMaskClips(null);
        }
        ClearGdiBaseFrameCache();
        Invalidate();
    }

    private void ClearSymbolEditingReferenceRaster()
    {
        _direct2DRenderer.ClearSymbolEditingReference();
        _symbolReferenceBitmap?.Dispose();
        _symbolReferenceBitmap = null;
        ClearSymbolReferenceGdiTint();
        _symbolReferenceView = null;
        _symbolReferenceNavigationSettleDeadline = 0;
        _symbolReferenceAwaitingSharpRaster = false;
        _failedSymbolReferenceView = null;
        _symbolReferenceRasterSource = null;
    }

    private void PulseSymbolReferenceNavigationPreview()
    {
        if (!NavigationPreviewEnabled || _symbolReferenceRasterSource is null
            || SymbolEditingReferenceOpacity <= 0f || !IsHandleCreated || _disposingResources
            || RenderingCanvasOutput) return;
        _symbolReferenceNavigationSettleDeadline = PulseZoomLodIdleTimer();
        _symbolReferenceAwaitingSharpRaster = true;
    }

    internal Matrix3x2 GetSymbolEditingScreenTransform()
    {
        var origin = RotateCanvasScreenPoint(new PointF(
            (float)(Width * 0.5 + (-(double)CameraX / VectorUnits.UnitsPerPixel * Zoom)),
            (float)(Height * 0.5 + (-(double)CameraY / VectorUnits.UnitsPerPixel * Zoom))));
        var scale = VectorUnits.PixelsPerUnit * Zoom;
        var cos = MathF.Cos(PlanarCanvasRotation) * scale;
        var sin = MathF.Sin(PlanarCanvasRotation) * scale;
        return new(cos, sin, -sin, cos, origin.X, origin.Y);
    }

    private SymbolReferenceView GetSymbolReferenceView(SymbolEditReference reference)
        => new(ClientSize, reference.ParentToLocal * GetSymbolEditingScreenTransform(), BackColor.ToArgb());

    internal StageControl? PrepareLiveSymbolReference(out bool mirrored)
    {
        mirrored = false;
        if (SymbolEditingReference is not { Projected: false } reference || RenderingCanvasOutput || PlaybackActive
            || reference.MaskClips.Length != 0 || reference.Scene.HasObjectDistortions
            || reference.Underlay?.HasObjectDistortions == true
            || reference.Canvas?.Settings.BackgroundKind == SceneBackgroundKind.MinecraftEnvironment)
            return null;

        var view = GetSymbolReferenceView(reference);
        mirrored = view.View.GetDeterminant() < 0;
        if (mirrored)
        {
            // Draw through a normal camera, then flip its viewport pixel for pixel.
            view = view with { View = view.View * new Matrix3x2(-1, 0, 0, 1, view.Size.Width, 0) };
        }
        if (!TryGetSymbolReferenceCamera(view, out var center, out var rotation, out var scale)) return null;

        var stage = _symbolReferenceStage ??= new StageControl(new VectorScene(), initializeRulers: false);
        BindSymbolReferenceStage(stage, reference);
        stage.BitmapImageResolver = asset => TryDecodeBitmapImage(asset, out var raster) ? raster : null;
        stage.BitmapImageKeyResolver = asset => TryGetBitmapImageKey(asset, out var key) ? key : null;
        stage.BitmapImageSamplingProvider = BitmapImageSampling;
        ConfigureSymbolReferenceViewport(stage, reference,
            new(view.Size, center, rotation, scale, default, default), BackColor);
        return stage.RendersReferenceProjection ? null : stage;
    }

    private static bool TryGetSymbolReferenceCamera(SymbolReferenceView view, out Vector2 center,
        out float rotation, out float scale)
    {
        center = default;
        rotation = default;
        var transform = view.View;
        scale = new Vector2(transform.M11, transform.M12).Length();
        // The planar camera represents rotation and uniform positive scale. Test
        // the linear part directly, independent of pan, viewport and raster rounding.
        var tolerance = scale * .00001f;
        if (view.Size.Width <= 0 || view.Size.Height <= 0 || !float.IsFinite(scale) || scale <= 0
            || MathF.Abs(transform.M11 - transform.M22) > tolerance
            || MathF.Abs(transform.M12 + transform.M21) > tolerance
            || !Matrix3x2.Invert(transform, out var inverse)) return false;
        center = Vector2.Transform(new(view.Size.Width * .5f, view.Size.Height * .5f), inverse);
        rotation = MathF.Atan2(transform.M12, transform.M11);
        return float.IsFinite(center.X) && float.IsFinite(center.Y);
    }

    internal Bitmap? GetSymbolEditingReferenceRaster(out Matrix3x2 bitmapToScreen, bool allowDeferred = false)
    {
        bitmapToScreen = Matrix3x2.Identity;
        if (SymbolEditingReference is not { } reference || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return null;

        var key = GetSymbolReferenceView(reference);
        if (_symbolReferenceView == key && _symbolReferenceBitmap is { } cached)
        {
            bitmapToScreen = _symbolReferenceBitmapToScreen;
            return cached;
        }
        if (allowDeferred && _paintInProgress && !RenderingCanvasOutput && NavigationPreviewEnabled
            && !_disposingResources
            && _symbolReferenceView is { } previous && previous.Size == key.Size
            && previous.Background == key.Background && _symbolReferenceBitmap is { } preview
            && _symbolReferenceRasterSource is { } source)
        {
            var transform = _symbolReferenceRasterToParent * key.View;
            if (transform.M11 > 0 && transform.M11 <= 1.00001f
                && transform.M22 > 0 && transform.M22 <= 1.00001f
                && Math.Abs(transform.M12) < .000001f && Math.Abs(transform.M21) < .000001f
                && transform.M31 <= 0 && transform.M32 <= 0
                && preview.Width * transform.M11 + transform.M31 >= Width
                && preview.Height * transform.M22 + transform.M32 >= Height)
            {
                bitmapToScreen = transform;
                return preview;
            }
            if (_symbolReferenceAwaitingSharpRaster && previous.View.M11 == key.View.M11 && previous.View.M12 == key.View.M12
                && previous.View.M21 == key.View.M21 && previous.View.M22 == key.View.M22)
            {
            if (_symbolReferenceNavigationSettleDeadline != 0 || _symbolReferenceRasterJob is not null)
            {
                bitmapToScreen = _symbolReferenceRasterToParent * key.View;
                return preview;
            }
            if (_failedSymbolReferenceView != key
                && TryPlanSymbolReferenceRaster(reference, key, overscan: true, out var deferredPlan))
            {
                QueueSymbolReferenceRaster(reference, source, key, deferredPlan);
                bitmapToScreen = _symbolReferenceRasterToParent * key.View;
                return preview;
            }
            }
        }

        if (!TryPlanSymbolReferenceRaster(reference, key, overscan: !_smoothZoomActive, out var plan)) return null;
        bitmapToScreen = plan.ToScreen;
        var stage = _symbolReferenceStage ??= new StageControl(new VectorScene(), initializeRulers: false);
        var capture = BeginOffscreenCapture();
        try
        {
            BindSymbolReferenceStage(stage, reference);
            stage.BitmapImageResolver = BitmapImageResolver;
            stage.BitmapImageKeyResolver = BitmapImageKeyResolver;
            stage.BitmapImageSamplingProvider = BitmapImageSamplingProvider;
            var raster = RenderSymbolReferenceStage(stage, reference, plan, BackColor);
            InstallSymbolReferenceRaster(key, plan, raster);
            if (reference.ReferenceScene?.LightingInitialized != true && _symbolReferenceRasterSource is null)
                _symbolReferenceRasterSource = CaptureSymbolReferenceRasterSource(reference);
            return raster;
        }
        finally
        {
            EndOffscreenCapture(capture);
        }
    }

    private bool TryPlanSymbolReferenceRaster(SymbolEditReference reference, SymbolReferenceView view,
        bool overscan, out SymbolReferenceRasterPlan plan)
    {
        plan = default;
        var parentToScreen = view.View;
        if (view.Size.Width <= 0 || view.Size.Height <= 0
            || !Matrix3x2.Invert(parentToScreen, out var screenToParent)) return false;

        var screenCenter = new Vector2(Width * .5f, Height * .5f);
        var center = Vector2.Transform(screenCenter, screenToParent);
        var rotation = MathF.Atan2(parentToScreen.M12, parentToScreen.M11);
        var scale = MathF.Sqrt(MathF.Abs(parentToScreen.GetDeterminant()));
        if (!float.IsFinite(scale) || scale <= 0) return false;
        var linear = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateRotation(rotation);
        var screenToRaster = screenToParent * Matrix3x2.CreateTranslation(-center) * linear;
        var halfWidth = MathF.Abs(screenToRaster.M11) * screenCenter.X + MathF.Abs(screenToRaster.M21) * screenCenter.Y;
        var halfHeight = MathF.Abs(screenToRaster.M12) * screenCenter.X + MathF.Abs(screenToRaster.M22) * screenCenter.Y;
        // A skewed placement can need a larger parent viewport. Limit that extra surface
        // while retaining the complete visible region. Ordinary views render at native size.
        var fit = MathF.Min(1, MathF.Min(Width / halfWidth, Height / halfHeight));
        scale *= fit;
        var size = new Size(Math.Max(1, (int)MathF.Ceiling(2 * halfWidth * fit - .001f)),
            Math.Max(1, (int)MathF.Ceiling(2 * halfHeight * fit - .001f)));
        // Reserve a margin for translating the reference during a pan.
        if (NavigationPreviewEnabled && overscan && size == ClientSize)
        {
            var dx = Math.Min(160, size.Width / 8);
            var dy = Math.Min(120, size.Height / 8);
            var expanded = Size.Add(size, new Size(2 * dx, 2 * dy));
            var filterZoom = scale / (reference.Projected ? ReferenceProjectionScale : VectorUnits.PixelsPerUnit);
            var padding = LayerFilterBounds.GetPadding(reference.Scene, filterZoom);
            if (reference.Underlay is { } underlay)
            {
                var child = LayerFilterBounds.GetPadding(underlay, filterZoom);
                padding = new SymbolFilterPadding(padding.Left + child.Left, padding.Top + child.Top,
                    padding.Right + child.Right, padding.Bottom + child.Bottom);
            }
            if (LayerFilterBounds.ApplyCompositeBudget(expanded, HeadroomFilterPadding(padding))
                is { FiltersEnabled: true, FilterScaleFactor: >= 1f })
                size = expanded;
        }
        if (overscan && NavigationPreviewEnabled && reference.Projected && reference.Scene.ObjectCount >= 1024
            && (long)size.Width * size.Height <= 2100000 && size.Width <= 4096 && size.Height <= 4096
            && LayerFilterBounds.ApplyCompositeBudget(new Size(size.Width * 2, size.Height * 2),
                HeadroomFilterPadding(LayerFilterBounds.GetPadding(reference.Scene, scale * 2 / ReferenceProjectionScale)))
                is { FiltersEnabled: true, FilterScaleFactor: >= 1f } && reference.Underlay is null)
        {
            size = new Size(size.Width * 2, size.Height * 2);
            scale *= 2;
        }
        var rasterCenter = new Vector2(size.Width * .5f, size.Height * .5f);
        var parentToRaster = Matrix3x2.CreateTranslation(-center)
            * Matrix3x2.CreateScale(scale) * Matrix3x2.CreateRotation(rotation)
            * Matrix3x2.CreateTranslation(rasterCenter);
        if (!Matrix3x2.Invert(parentToRaster, out var rasterToParent)) return false;
        var bitmapToScreen = rasterToParent * parentToScreen;
        if (size == ClientSize
            && MathF.Abs(bitmapToScreen.M11 - 1) < .00001f && MathF.Abs(bitmapToScreen.M22 - 1) < .00001f
            && MathF.Abs(bitmapToScreen.M12) < .00001f && MathF.Abs(bitmapToScreen.M21) < .00001f
            && MathF.Abs(bitmapToScreen.M31) < .01f && MathF.Abs(bitmapToScreen.M32) < .01f)
            bitmapToScreen = Matrix3x2.Identity;

        plan = new(size, center, rotation, scale, rasterToParent, bitmapToScreen);
        return true;
    }

    private static void BindSymbolReferenceStage(StageControl stage, SymbolEditReference reference)
    {
        if (ReferenceEquals(stage.Scene, reference.Scene)) return;
        stage.BindScene(reference.Scene);
        stage.ConfigureReferenceView(reference.ReferenceScene, SceneDimension.TwoD);
        stage.SetCanvasPresentation(reference.Canvas);
        stage.SetSceneCompositionResult(reference.Composition, reference.CompositionScene);
        stage.BindUnderlaySceneCore(reference.Underlay, reference.UnderlayRanges, reference.UnderlayComposition);
        stage.SetSceneCompositionMaskClips(reference.MaskClips);
    }

    private static void ConfigureSymbolReferenceViewport(StageControl stage, SymbolEditReference reference,
        SymbolReferenceRasterPlan plan, Color background)
    {
        stage.Size = plan.Size;
        stage.BackColor = background;
        stage.WorldGridOpacity = reference.GridOpacity;
        stage.WorldGridType = reference.GridType;
        stage._frame = reference.Frame;
        stage.CameraX = plan.Center.X;
        stage.CameraY = plan.Center.Y;
        stage.Zoom = plan.Scale / VectorUnits.PixelsPerUnit;
        stage.CanvasRotation = plan.Rotation;
        if (reference.Projected)
        {
            stage._referenceZoomScale = plan.Scale / ReferenceProjectionScale;
            stage._referenceTargetX = plan.Center.X;
            stage._referenceTargetY = -plan.Center.Y - plan.Size.Height * .08f / plan.Scale;
        }
    }

    private static Bitmap RenderSymbolReferenceStage(StageControl stage, SymbolEditReference reference,
        SymbolReferenceRasterPlan plan, Color background)
    {
        ConfigureSymbolReferenceViewport(stage, reference, plan, background);
        var capture = stage.BeginOffscreenCapture();
        try
        {
            return stage.RenderBaseBitmap().Bitmap;
        }
        finally
        {
            stage.EndOffscreenCapture(capture);
            stage.ClearBitmapLookups();
        }
    }

    private void InstallSymbolReferenceRaster(SymbolReferenceView key, SymbolReferenceRasterPlan plan, Bitmap raster)
    {
        ClearSymbolReferenceGdiTint();
        _symbolReferenceBitmap?.Dispose();
        _symbolReferenceBitmap = raster;
        _symbolReferenceView = key;
        _symbolReferenceBitmapToScreen = plan.ToScreen;
        _symbolReferenceRasterToParent = plan.ToParent;
        _symbolReferenceAwaitingSharpRaster = false;
        _failedSymbolReferenceView = null;
    }

    private void ClearSymbolReferenceGdiTint()
    {
        _symbolReferenceGdiTint?.Dispose();
        _symbolReferenceGdiTint = null;
    }

    private Bitmap GetSymbolReferenceGdiTint(Bitmap image)
    {
        var alpha = SymbolEditingVeilAlpha;
        if (_symbolReferenceGdiTint is { } cached && _symbolReferenceGdiTintAlpha == alpha)
            return cached;
        ClearSymbolReferenceGdiTint();
        var tinted = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var graphics = Graphics.FromImage(tinted);
            graphics.Clear(BackColor);
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = SymbolEditingReferenceOpacity });
            graphics.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height),
                0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
        }
        catch
        {
            tinted.Dispose();
            throw;
        }
        _symbolReferenceGdiTintAlpha = alpha;
        return _symbolReferenceGdiTint = tinted;
    }

    private SymbolReferenceRasterSource CaptureSymbolReferenceRasterSource(SymbolEditReference reference)
    {
        // Resolve through the owning document on the UI thread. Only decoded,
        // immutable pixel buffers and dedicated scene copies reach the worker.
        var images = new Dictionary<string, (BitmapImageRaster? Raster, BitmapSampling Sampling)>(StringComparer.Ordinal);
        var scene = reference.Scene.CreateSnapshot();
        var underlay = reference.Underlay?.CreateSnapshot();
        var masks = reference.MaskClips.Select(clip => (Clip: clip, Scene: clip.MaskScene.CreateSnapshot())).ToArray();
        void CaptureImages(VectorSceneSnapshot snapshot)
        {
            foreach (var (_, data) in snapshot.BitmapObjectView)
                if (data.IsValid && !images.ContainsKey(data.ImageAssetId))
                    images.Add(data.ImageAssetId, (BitmapImageResolver?.Invoke(data.ImageAssetId),
                        BitmapImageSampling(data.ImageAssetId)));
        }
        CaptureImages(scene);
        if (underlay is not null) CaptureImages(underlay);
        foreach (var mask in masks) CaptureImages(mask.Scene);
        return new(scene, underlay, masks, images);
    }

    private void QueueSymbolReferenceRaster(SymbolEditReference reference, SymbolReferenceRasterSource source,
        SymbolReferenceView key, SymbolReferenceRasterPlan plan)
    {
        var completed = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            Bitmap? raster = null;
            try
            {
                var scene = RestoreSymbolReferenceScene(source.Scene);
                var underlay = source.Underlay is { } snapshot ? RestoreSymbolReferenceScene(snapshot) : null;
                var workerReference = reference with
                {
                    Scene = scene,
                    Underlay = underlay,
                    CompositionScene = ReferenceEquals(reference.CompositionScene, reference.Scene) ? scene
                        : reference.CompositionScene is null ? null : underlay,
                    MaskClips = source.Masks.Select(pair => pair.Clip with
                    {
                        TargetScene = ReferenceEquals(pair.Clip.TargetScene, reference.Scene) ? scene : underlay!,
                        MaskScene = RestoreSymbolReferenceScene(pair.Scene)
                    }).ToArray(),
                    ReferenceScene = null
                };
                using var stage = new StageControl(new VectorScene(), initializeRulers: false);
                stage.BitmapImageResolver = id => source.Images.GetValueOrDefault(id).Raster;
                stage.BitmapImageSamplingProvider = id => source.Images.TryGetValue(id, out var image)
                    ? image.Sampling : BitmapSampling.Linear;
                BindSymbolReferenceStage(stage, workerReference);
                raster = RenderSymbolReferenceStage(stage, workerReference, plan, Color.FromArgb(key.Background));
            }
            catch (Exception ex)
            {
                raster?.Dispose();
                raster = null;
                AppLog.Warn($"Symbol reference preparation failed: {ex.Message}");
            }
            finally { completed.TrySetResult(raster); }
        }) { IsBackground = true, Name = "Symbol reference rendering", Priority = ThreadPriority.BelowNormal };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        _symbolReferenceRasterJob = new(reference, key, plan, completed.Task);
        if (_symbolReferenceRasterTimer is null)
        {
            _symbolReferenceRasterTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _symbolReferenceRasterTimer.Tick += (_, _) => AcceptSymbolReferenceRaster();
        }
        _symbolReferenceRasterTimer.Start();
    }

    private void AcceptSymbolReferenceRaster()
    {
        if (_paintInProgress || _offscreenCaptureInProgress
            || _symbolReferenceRasterJob is not { Raster.IsCompleted: true } job) return;
        _symbolReferenceRasterTimer?.Stop();
        _symbolReferenceRasterJob = null;
        var raster = job.Raster.Result;
        if (!ReferenceEquals(SymbolEditingReference, job.Reference) || _disposingResources)
        {
            raster?.Dispose();
            if (_symbolReferenceAwaitingSharpRaster && !_disposingResources) RequestSymbolReferenceFrame();
            return;
        }
        var current = GetSymbolReferenceView(job.Reference);
        if (current == job.View && _symbolReferenceView != current)
        {
            if (raster is not null) InstallSymbolReferenceRaster(job.View, job.Plan, raster);
            else _failedSymbolReferenceView = job.View;
        }
        else raster?.Dispose();
        RequestSymbolReferenceFrame();
    }

    private void RequestSymbolReferenceFrame() =>
        RequestStageFrame(basePresentationChanged: true, preserveSelectionRenderCache: true,
            preserveReference3DWorkspaceFrameCache: true, editorNavigationOnly: true);

    private void DisposeSymbolReferencePreparation()
    {
        _symbolReferenceRasterTimer?.Dispose();
        _symbolReferenceRasterTimer = null;
        if (_symbolReferenceRasterJob is not { } job) return;
        _symbolReferenceRasterJob = null;
        _ = job.Raster.ContinueWith(static completed => completed.Result?.Dispose(),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void DrawSymbolEditingReferenceGdi(Graphics graphics)
    {
        if (SymbolEditingReference is null) return;
        graphics.Clear(BackColor);
        var opacity = SymbolEditingReferenceOpacity;
        if (opacity <= 0f || GetSymbolEditingReferenceRaster(out var transform, allowDeferred: true) is not { } image) return;
        var bakeTint = opacity < 1f && BackColor.A == 255;
        if (bakeTint) image = GetSymbolReferenceGdiTint(image);
        var state = graphics.Save();
        try
        {
            using var matrix = new Matrix(transform.M11, transform.M12, transform.M21,
                transform.M22, transform.M31, transform.M32);
            graphics.MultiplyTransform(matrix);
            graphics.CompositingMode = CompositingMode.SourceOver;
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            if (bakeTint || opacity == 1f)
            {
                graphics.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height),
                    0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
                return;
            }
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
            graphics.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height),
                0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
        }
        finally { graphics.Restore(state); }
    }

    internal SymbolEditReference CaptureSymbolEditingReference(string rootInstanceId,
        Matrix3x2 parentToLocal, bool nested)
    {
        var parent = Scene;
        var underlay = UnderlayScene;
        var composition = nested ? _underlayCompositionResult : _sceneCompositionResult;
        var compositionScene = nested ? underlay : _sceneCompositionResultScene;
        var parentCopy = CloneSymbolReferenceScene(parent);
        var underlayCopy = underlay is null ? null : CloneSymbolReferenceScene(underlay);
        var compositionCopy = ReferenceEquals(compositionScene, parent) ? parentCopy
            : ReferenceEquals(compositionScene, underlay) ? underlayCopy : null;
        if (compositionCopy is not null)
        {
            // Preserve indices, masks and shared layers. Only the editable placement is hidden.
            for (var index = 0; index < compositionCopy.ObjectCount; index++)
                if (composition?.TryGetOwner(index, out var owner) == true && owner.RootInstanceId == rootInstanceId)
                    compositionCopy.ObjectHidden[index] = true;
        }
        var masks = new List<SceneCompositionMaskClip>();
        foreach (var clip in _sceneCompositionMaskClips)
        {
            var target = ReferenceEquals(clip.TargetScene, parent) ? parentCopy
                : ReferenceEquals(clip.TargetScene, underlay) ? underlayCopy : null;
            if (target is not null) masks.Add(clip with { TargetScene = target, MaskScene = CloneSymbolReferenceScene(clip.MaskScene) });
        }
        return new(parentCopy, underlayCopy, nested ? null : composition, nested ? null : compositionCopy,
            _underlayCompositionResult, _underlayHostLayerRanges, masks.ToArray(),
            nested ? null : CanvasPresentation, nested ? null : _referenceSceneDefinition,
            !nested && RendersReferenceProjection, nested ? 0 : WorldGridOpacity, WorldGridType, Frame, parentToLocal);

    }

    private static VectorScene CloneSymbolReferenceScene(VectorScene scene) =>
        RestoreSymbolReferenceScene(scene.CreateWholeObjectTranslationSnapshot());

    private static VectorScene RestoreSymbolReferenceScene(VectorSceneSnapshot snapshot)
    {
        var copy = new VectorScene();
        // This is a private snapshot of a live scene, including the exact
        // curves and their existing samples. Copy both without re-flattening.
        copy.RestorePlaybackGeometry(snapshot);
        return copy;
    }
}
