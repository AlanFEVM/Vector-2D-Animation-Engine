using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Color4 = Vortice.Mathematics.Color4;
using SizeI = Vortice.Mathematics.SizeI;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    internal long SelectionRenderRevision { get; private set; }
    internal long SelectionGeometryRevision { get; private set; }
    private bool _selectionZoomPreviewActive;
    internal bool SelectionZoomPreviewActive => _selectionZoomPreviewActive;
}

internal sealed partial class Direct2DStageRenderer
{
    private ID2D1CommandList? _selectionCommands;
    private ID2D1Bitmap1? _selectionPanBitmap;
    private Rectangle _selectionPanBounds;
    private SelectionCommandKey _selectionCommandKey;
    private PointF _selectionCommandCamera;
    private float _selectionCommandZoom;
    private PointF _selectionCommandBitmapMoveOffset;
    private bool _recordingSelectionCommands;
    private VectorScene? _selectionObservedScene;
    private long _selectionObservedGeometry;
    internal long SelectionCommandBuilds { get; private set; }
    internal long SelectionCommandReuses { get; private set; }

    private readonly record struct SelectionCommandKey(
        StageControl Stage, VectorScene Scene, long Revision, long Geometry, long Summary,
        long ActiveContent, int Frame, Size Size, float Pulse, float Rotation, ulong Layers, int ObjectAccent, int Dpi, float PatternZoom,
        SelectionArrowSettings ArrowSettings, bool BitmapMove, long Occlusion);

    private bool TryDrawCachedSelection(StageControl stage)
    {
        var bitmapMove = stage.UsesObjectSelectionOverlay
            && stage.TryGetBitmapMoveSelectionTranslation(out _);
        var changingGeometry = ReferenceEquals(_selectionObservedScene, stage.Scene)
            && _selectionObservedGeometry != stage.Scene.GeometryRevision;
        _selectionObservedScene = stage.Scene;
        _selectionObservedGeometry = stage.Scene.GeometryRevision;
        if (_target is not ID2D1DeviceContext context
            || stage.SelectionFeedbackSuppressed
            // 组件外框直接投影，避免视图变化时重录整张选择命令列表。
            || stage.UsesObjectSelectionOverlay && (stage.UsesOnlyImportedComponentBoxes || stage.UsesOnlyBlockChunkBoxes) && !bitmapMove
            || stage.SelectedObjects.Count < 64 && !bitmapMove && !HasComplexSelection(stage)
            || stage.UsesReferenceProjection
            || stage.MarqueeVisible
            || stage.HasDistortPreview)
        {
            ClearSelectionCommands();
            return false;
        }

        // A transform changes every selected outline on every pointer frame.
        // Recording a command list that cannot be replayed adds an EndDraw/
        // target-switch round trip. Draw the same complete overlay directly;
        // stable geometry (including camera pan and drag previews) keeps reuse.
        if (stage.Capture && changingGeometry && !bitmapMove)
        {
            ClearSelectionCommands();
            return false;
        }

        var replayZoom = !stage.UsesObjectSelectionOverlay && stage.SelectionZoomPreviewActive && _selectionCommands is not null;
        var pulse = stage.UsesObjectSelectionOverlay ? 0 : replayZoom
            ? _selectionCommandKey.Pulse
            : stage.SelectionHighlightPulse;
        var key = new SelectionCommandKey(stage, stage.Scene,
            bitmapMove ? stage.BitmapMoveSelectionRevision : stage.SelectionRenderRevision,
            stage.Scene.GeometryRevision, stage.Scene.SummaryRevision, stage.Scene.ActiveContentRevision,
            stage.Frame, stage.ClientSize, pulse, stage.PlanarCanvasRotation,
            StageControl.GetReference3DWorkspaceFrameLayerRenderState(stage.Scene, stage.Frame),
            stage.UsesObjectSelectionOverlay ? Theme.Accent.ToArgb() : 0, stage.DeviceDpi,
            replayZoom ? _selectionCommandZoom : stage.Zoom, stage.SelectionArrows, bitmapMove, stage.SelectionOcclusionState);
        if (_selectionCommands is null || key != _selectionCommandKey)
        {
            ClearSelectionCommands();
            using var previousTarget = context.Target;
            var previousTransform = context.Transform;
            context.EndDraw().CheckError();
            var commands = context.CreateCommandList();
            try
            {
                context.Target = commands;
                context.BeginDraw();
                try
                {
                    // The recorded commands stay anchored to the committed selection. A
                    // selection drag is a pure screen translation, so it is applied to the
                    // replayed image below instead of rebuilding the whole overlay every
                    // pointer move.
                    _recordingSelectionCommands = true;
                    DrawSelectionCore(stage);
                }
                finally
                {
                    _recordingSelectionCommands = false;
                    context.EndDraw().CheckError();
                }
                commands.Close().CheckError();
                _selectionCommands = commands;
                _selectionCommandKey = key;
                _selectionCommandCamera = new PointF(stage.CameraX, stage.CameraY);
                _selectionCommandZoom = stage.Zoom;
                _selectionCommandBitmapMoveOffset = bitmapMove
                    && stage.TryGetBitmapMoveSelectionTranslation(out var recordedOffset) ? recordedOffset : PointF.Empty;
                SelectionCommandBuilds++;
            }
            catch
            {
                commands.Dispose();
                throw;
            }
            finally
            {
                context.Target = previousTarget;
                context.Transform = previousTransform;
                context.BeginDraw();
            }
        }
        else SelectionCommandReuses++;

        var dragOffset = stage.SelectionDragPreviewOffset;
        if (bitmapMove && stage.TryGetBitmapMoveSelectionTranslation(out var bitmapOffset))
            dragOffset = new PointF(dragOffset.X + bitmapOffset.X - _selectionCommandBitmapMoveOffset.X,
                dragOffset.Y + bitmapOffset.Y - _selectionCommandBitmapMoveOffset.Y);
        var cos = MathF.Cos(stage.PlanarCanvasRotation);
        var sin = MathF.Sin(stage.PlanarCanvasRotation);
        var worldX = ((double)_selectionCommandCamera.X - stage.CameraX + dragOffset.X) / VectorUnits.UnitsPerPixel * stage.Zoom;
        var worldY = ((double)_selectionCommandCamera.Y - stage.CameraY + dragOffset.Y) / VectorUnits.UnitsPerPixel * stage.Zoom;
        var scale = stage.Zoom / _selectionCommandZoom;
        var translateX = stage.Width * 0.5f * (1f - scale)
            + (float)(worldX * cos - worldY * sin);
        var translateY = stage.Height * 0.5f * (1f - scale)
            + (float)(worldX * sin + worldY * cos);
        var transform = context.Transform;
        if (_gpuDevice is not null && transform.IsIdentity && scale == 1 && !stage.UsesObjectSelectionOverlay
            && !stage.SelectionDragPreviewActive && stage.SelectedObjects.Count >= 512
            && (stage.Capture || stage.CameraInMotion)
            && TryDrawIntegerPannedSelection(context, stage.ClientSize, translateX, translateY)) return true;
        try
        {
            context.Transform = transform
                * Matrix3x2.CreateScale(scale)
                * Matrix3x2.CreateTranslation(translateX, translateY);
            context.DrawImage(_selectionCommands, null, null,
                stage.UsesObjectSelectionOverlay ? InterpolationMode.NearestNeighbor : InterpolationMode.Linear,
                CompositeMode.SourceOver);
        }
        finally { context.Transform = transform; }
        return true;
    }

    private bool TryDrawIntegerPannedSelection(ID2D1DeviceContext context, Size viewport, float translateX, float translateY)
    {
        var x = MathF.Round(translateX);
        var y = MathF.Round(translateY);
        if (!float.IsFinite(x) || !float.IsFinite(y) || MathF.Abs(x) > 10_000_000 || MathF.Abs(y) > 10_000_000
            || viewport.Width is <= 0 or > 4096 || viewport.Height is <= 0 or > 4096
            || MathF.Abs(x - translateX) > 0.0001f || MathF.Abs(y - translateY) > 0.0001f) return false;

        var visible = new Rectangle(-(int)x, -(int)y, viewport.Width, viewport.Height);
        if (_selectionPanBitmap is null || !_selectionPanBounds.Contains(visible))
        {
            var bounds = visible;
            bounds.Inflate(Math.Min(256, (4096 - viewport.Width) / 2), Math.Min(256, (4096 - viewport.Height) / 2));
            using var previous = context.Target;
            var bitmap = context.CreateBitmap(new SizeI(bounds.Width, bounds.Height), IntPtr.Zero, 0,
                new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,
                    Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
            try
            {
                // Keep enough surrounding pixels to reuse during a pan. Selections
                // wider than the target are replayed when the viewport leaves this region.
                context.Target = bitmap;
                context.Transform = Matrix3x2.CreateTranslation(-bounds.X, -bounds.Y);
                context.Clear(new Color4(0, 0, 0, 0));
                context.DrawImage(_selectionCommands!, InterpolationMode.Linear);
                _selectionPanBitmap?.Dispose();
                _selectionPanBitmap = bitmap;
                _selectionPanBounds = bounds;
            }
            finally
            {
                context.Target = previous;
                context.Transform = Matrix3x2.Identity;
                if (!ReferenceEquals(_selectionPanBitmap, bitmap)) bitmap.Dispose();
            }
        }

        var raster = _selectionPanBounds;
        context.DrawBitmap(_selectionPanBitmap, Rect(raster.X + x, raster.Y + y, raster.Width, raster.Height),
            1, BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, raster.Width, raster.Height));
        return true;
    }

    private static bool HasComplexSelection(StageControl stage)
    {
        long atoms = 0;
        foreach (var objectIndex in stage.SelectedObjects)
        {
            if ((uint)objectIndex >= stage.Scene.ObjectCount) continue;
            atoms += stage.Scene.AtomCount[objectIndex];
            if (atoms >= 1024) return true;
        }
        return false;
    }

    private void ClearSelectionCommands()
    {
        _selectionPanBitmap?.Dispose();
        _selectionPanBitmap = null;
        _selectionCommands?.Dispose();
        _selectionCommands = null;
        _selectionCommandKey = default;
        _selectionCommandZoom = 0;
        ClearMergedSelectionGeometry();
    }

    internal void InvalidateSelectionCommands() => ClearSelectionCommands();
}
