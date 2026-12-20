using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

internal sealed record SceneCanvasPresentation(
    SceneCanvasSettings Settings,
    BitmapImageRaster? Image,
    SizeF ImagePixelSize,
    bool PointSampling,
    decimal Fps = 24,
    BitmapImageRaster? MoonTexture = null,
    SceneDefinition? SurfaceScene = null);

internal static class SceneCanvasCheckerboard
{
    internal static BitmapImageRaster Raster { get; } = Create();

    private static BitmapImageRaster Create()
    {
        var raster = new BitmapImageRaster(new BitmapImageRasterKey("scene-canvas-checkerboard", 16, 16));
        for (var row = 0; row < 16; row++)
            for (var column = 0; column < 16; column++)
            {
                var dark = ((row / 8 + column / 8) & 1) != 0;
                var offset = row * raster.Stride + column * 4;
                raster.Pixels[offset] = (byte)(dark ? 182 : 212);
                raster.Pixels[offset + 1] = (byte)(dark ? 178 : 208);
                raster.Pixels[offset + 2] = (byte)(dark ? 175 : 205);
                raster.Pixels[offset + 3] = 255;
            }
        return raster;
    }
}

internal sealed partial class StageControl
{
    internal SceneCanvasPresentation? CanvasPresentation { get; private set; }
    private bool _renderingCanvasOutput;

    internal SceneEnvironmentSettings? CanvasEnvironment => CanvasPresentation?.Settings is
        { BackgroundKind: SceneBackgroundKind.MinecraftEnvironment } settings ? settings.Environment : null;

    internal double EnvironmentSubframeSeconds { get; set; }
    internal double EnvironmentSeconds => CanvasEnvironment is { IsAnimated: true }
        ? Frame / (double)CanvasPresentation!.Fps + EnvironmentSubframeSeconds : 0;

    internal PointF EnvironmentCameraOffset(SceneShotSettings? shot) => shot is { } camera
        ? new PointF(camera.X / CanvasWorldWidth, camera.Y / CanvasWorldHeight) : PointF.Empty;

    internal void DrawEnvironmentGdi(Graphics graphics, RectangleF bounds, SceneShotSettings? shot, SurfaceProjection? surface)
    {
        if (CanvasEnvironment is not { } environment) return;
        var seconds = EnvironmentSeconds;
        var frame = Frame + EnvironmentSubframeSeconds * (double)CanvasPresentation!.Fps;
        SceneEnvironmentPainter.Draw(graphics, bounds, environment, environment.SampleMinutes(frame, seconds),
            seconds, EnvironmentCameraOffset(shot), CanvasPresentation.MoonTexture, surface);
    }

    internal Vector2D.ExtensionContracts.EffectFrame SurfaceFrame(SurfaceProjection surface) =>
        new(CanvasEnvironment!.Weather == EnvironmentWeather.Snow ? 2 : 1, surface.Width, surface.Height, EnvironmentSeconds);

    private void DrawSurfaceGdi(Graphics graphics, RectangleF? boundsOverride = null, SurfaceProjection? surface = null)
    {
        if (SceneEnvironmentPainter.SurfaceEffect is not { UsesTextures: true } effect) return;
        surface ??= EnvironmentSurface(null);
        if (surface is null) return;
        var bounds = boundsOverride ?? CanvasUnrotatedScreenBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var state = graphics.Save();
        try
        {
            if (boundsOverride is null && PlanarCanvasRotation != 0)
            {
                var rotation = CanvasScreenRotationTransform;
                using var transform = new Matrix(rotation.M11, rotation.M12, rotation.M21, rotation.M22, rotation.M31, rotation.M32);
                graphics.MultiplyTransform(transform);
            }
            graphics.TranslateTransform(bounds.X, bounds.Y);
            graphics.ScaleTransform(bounds.Width / surface.Width, bounds.Height / surface.Height);
            effect.DrawTextures(graphics, SurfaceFrame(surface), surface.Heights, surface, bounds.Width / surface.Width);
        }
        finally { graphics.Restore(state); }
    }

    internal int? SolidShotBackgroundArgb => CanvasPresentation?.Settings is
        { BackgroundKind: SceneBackgroundKind.Solid } settings ? settings.ColorArgb : null;

    internal float CanvasWorldWidth => CanvasPresentation is { } canvas
        ? VectorUnits.FromPixels(canvas.Settings.Width) : Scene.StageWidth;
    internal float CanvasWorldHeight => CanvasPresentation is { } canvas
        ? VectorUnits.FromPixels(canvas.Settings.Height) : Scene.StageHeight;

    internal void SetCanvasPresentation(SceneCanvasPresentation? presentation)
    {
        if (CanvasPresentation == presentation) return;
        var sameSize = CanvasPresentation is { } old && presentation is not null
            && old.Settings.Width == presentation.Settings.Width && old.Settings.Height == presentation.Settings.Height;
        if (CanvasEnvironment is not null && presentation?.Settings.BackgroundKind != SceneBackgroundKind.MinecraftEnvironment)
            _direct2DRenderer.ClearEnvironmentSurface();
        CanvasPresentation = presentation;
        if (CanvasEnvironment is not { Weather: not EnvironmentWeather.Clear }) _surfaceProfile = null;
        ClearGdiBaseFrameCache();
        RequestStageFrame(basePresentationChanged: true, preserveSelectionRenderCache: sameSize,
            preserveReference3DRenderPlanCache: sameSize, preserveReferenceNavigation: sameSize);
    }

    internal RectangleF CanvasScreenBounds()
    {
        var points = CanvasScreenCorners();
        return RectangleF.FromLTRB(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    internal PointF[] CanvasScreenCorners()
    {
        var bounds = CanvasUnrotatedScreenBounds();
        return new[] { RotateCanvasScreenPoint(new PointF(bounds.Left, bounds.Top)),
            RotateCanvasScreenPoint(new PointF(bounds.Right, bounds.Top)),
            RotateCanvasScreenPoint(new PointF(bounds.Right, bounds.Bottom)),
            RotateCanvasScreenPoint(new PointF(bounds.Left, bounds.Bottom)) };
    }

    internal RectangleF CanvasUnrotatedScreenBounds()
    {
        if (CanvasPresentation is not { } canvas) return RectangleF.Empty;
        if (!_renderingCanvasOutput && (ReferenceDimension == SceneDimension.ThreeD
            || Reference2DViewDirection != ReferenceViewDirection.Front))
        {
            var available = new RectangleF(24, 24, Math.Max(1, Width - 48), Math.Max(1, Height - 48));
            var scale = Math.Min(available.Width / canvas.Settings.Width, available.Height / canvas.Settings.Height);
            var width = canvas.Settings.Width * scale;
            var height = canvas.Settings.Height * scale;
            return new RectangleF((Width - width) * 0.5f, (Height - height) * 0.5f, width, height);
        }
        var topLeft = UnrotateCanvasScreenPoint(WorldToScreen(-CanvasWorldWidth * 0.5f, -CanvasWorldHeight * 0.5f));
        var bottomRight = UnrotateCanvasScreenPoint(WorldToScreen(CanvasWorldWidth * 0.5f, CanvasWorldHeight * 0.5f));
        if (RendersReferenceProjection)
        {
            if (!TryProjectScenePosition(new System.Numerics.Vector3(-CanvasWorldWidth * 0.5f, -CanvasWorldHeight * 0.5f, 0),
                    out topLeft, out _)
                || !TryProjectScenePosition(new System.Numerics.Vector3(CanvasWorldWidth * 0.5f, CanvasWorldHeight * 0.5f, 0),
                    out bottomRight, out _)) return RectangleF.Empty;
            topLeft = UnrotateCanvasScreenPoint(topLeft);
            bottomRight = UnrotateCanvasScreenPoint(bottomRight);
        }
        return RectangleF.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    internal void DrawCanvasBackgroundGdi(Graphics graphics, RectangleF? boundsOverride = null,
        SceneShotSettings? shot = null, SurfaceProjection? surface = null)
    {
        if (CanvasPresentation is not { } canvas) return;
        var bounds = boundsOverride ?? CanvasUnrotatedScreenBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var state = graphics.Save();
        try
        {
            if (boundsOverride is null && PlanarCanvasRotation != 0)
            {
                var rotation = CanvasScreenRotationTransform;
                using var transform = new Matrix(rotation.M11, rotation.M12, rotation.M21, rotation.M22, rotation.M31, rotation.M32);
                graphics.MultiplyTransform(transform);
            }
            graphics.SetClip(bounds, CombineMode.Intersect);
            if (CanvasEnvironment is not null)
            {
                DrawEnvironmentGdi(graphics, bounds, shot, surface ?? EnvironmentSurface(shot));
                return;
            }
            if (!_renderingCanvasOutput)
            {
                using var tile = SceneCanvasCheckerboard.Raster.AcquireBitmap();
                using var checker = new TextureBrush(tile.Bitmap, WrapMode.Tile);
                graphics.FillRectangle(checker, bounds);
            }
            if (canvas.Settings.BackgroundKind != SceneBackgroundKind.None)
            {
                using var color = new SolidBrush(Color.FromArgb(canvas.Settings.ColorArgb));
                graphics.FillRectangle(color, bounds);
            }
            if (canvas.Settings.BackgroundKind == SceneBackgroundKind.Image && canvas.Image is { } image)
            {
                var destination = SceneCanvasLayout.ResolveImageBounds(canvas.Settings, bounds, canvas.ImagePixelSize);
                if (!destination.IntersectsWith(bounds)) return;
                graphics.InterpolationMode = canvas.PointSampling
                    ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                using var lease = image.AcquireBitmap();
                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = canvas.Settings.ImageOpacity });
                graphics.DrawImage(lease.Bitmap, [
                    new PointF(destination.Left, destination.Top),
                    new PointF(destination.Right, destination.Top),
                    new PointF(destination.Left, destination.Bottom)
                ], new RectangleF(0, 0, image.PixelWidth, image.PixelHeight), GraphicsUnit.Pixel, attributes);
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private void DrawCanvasFrameGdi(Graphics graphics)
    {
        if (_renderingCanvasOutput || CanvasPresentation is not { } canvas) return;
        DrawSurfaceGdi(graphics);
        var bounds = CanvasScreenBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var corners = CanvasScreenCorners();
        using var path = new GraphicsPath();
        path.AddPolygon(corners);
        if (canvas.Settings.DimOutside)
        {
            using var outside = new Region(ClientRectangle);
            outside.Exclude(path);
            using var shade = new SolidBrush(Color.FromArgb(105, 0, 0, 0));
            graphics.FillRegion(shade, outside);
        }
        using var border = new Pen(Color.FromArgb(165, Theme.Muted), Math.Max(1f, DeviceDpi / 96f));
        graphics.DrawPolygon(border, corners);
    }

    internal void FitCanvas()
    {
        if (Width <= 0 || Height <= 0 || CanvasPresentation is null) return;
        _pendingVisibleWorldWidth = null;
        CancelSmoothZoom();
        EndZoomLodPreview(invalidate: false);
        CameraX = 0;
        CameraY = 0;
        var cosine = Math.Abs(MathF.Cos(PlanarCanvasRotation));
        var sine = Math.Abs(MathF.Sin(PlanarCanvasRotation));
        Zoom = Math.Clamp(Math.Min(Width / VectorUnits.ToPixels(CanvasWorldWidth * cosine + CanvasWorldHeight * sine),
            Height / VectorUnits.ToPixels(CanvasWorldWidth * sine + CanvasWorldHeight * cosine)) * 0.85f, 0.02f, 64f);
        if (RendersReferenceProjection && ReferenceDimension == SceneDimension.TwoD
            && Reference2DViewDirection == ReferenceViewDirection.Front)
        {
            CompleteReferenceCameraTransitionForDirectInput();
            _referenceZoomScale = Math.Clamp(Math.Min(Width / (CanvasWorldWidth * cosine + CanvasWorldHeight * sine),
                Height / (CanvasWorldWidth * sine + CanvasWorldHeight * cosine)) * 0.85f / 0.035f, 0.25f, 8f);
            _referenceTargetX = 0;
            _referenceTargetY = -Height * 0.08f / (0.035f * _referenceZoomScale);
            _referenceTargetZ = 0;
        }
        RefreshBrushTipCursorScale();
        if (CanPreviewPlanarShot)
            RequestStageFrame(basePresentationChanged: true, preserveReferenceNavigation: true, editorNavigationOnly: true);
        else Invalidate();
        RaiseViewChanged();
    }
}
