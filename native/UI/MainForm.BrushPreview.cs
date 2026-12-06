using System.Diagnostics;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private float _pressureBrushSizePoints = 10;
    private PressureBrushOptions _freehandPressureOptions = PressureBrushOptions.Default;
    private BrushShape? _pressureTipShape;
    private (int Roundness, int Angle) _pressureTipKey;

    private bool ActiveBrushContinuous() => _tool == ToolMode.PressureBrush || _drawSettings.BrushContinuous;

    private BrushShape ActiveBrushShape()
    {
        if (_tool != ToolMode.PressureBrush) return _brushShape;
        var options = _freehandDrawing ? _freehandPressureOptions : _drawSettings.PressureBrushOptions;
        var key = (options.Roundness, options.Angle);
        if (_pressureTipShape is null || _pressureTipKey != key)
        {
            _pressureTipKey = key;
            _pressureTipShape = BrushShape.CreateTraditionalBrush(
                TraditionalBrushTipKind.Round, options.Roundness, options.Angle);
        }
        return _pressureTipShape;
    }

    private int[] BuildBrushStrokeForCommit(DrawingToolCommit commit, Func<int[]> build)
    {
        try { return build(); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
            or OverflowException or Clipper2Lib.ClipperLibException)
        {
            RestoreCanvasMutationSnapshot(commit.Snapshot);
            SetProjectDirty(commit.WasDirty);
            AppLog.Error($"Brush creation was rolled back: {exception}");
            return [];
        }
    }

    private bool TryUpdateBrushAreaPreviewSafely()
    {
        try { return TryUpdateBrushAreaPreview(); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
            or OverflowException or Clipper2Lib.ClipperLibException)
        {
            if (_tool == ToolMode.Brush && KeepRegularBrushAreaPreview())
            {
                AppLog.Warn($"Brush area preview update failed; retaining the last contour: {exception.Message}");
                return true;
            }
            ClearShapeGradientBrushPreview();
            AppLog.Warn($"Brush area preview failed; the trajectory preview will be used: {exception.Message}");
            return false;
        }
    }

    private bool UsesRegularBrushAreaPreview() =>
        _tool == ToolMode.Brush && ActiveBrushContinuous()
        && (_freehandBrushSmoothing > 0 || !ActiveBrushShape().IsRadiallySymmetric);

    private const double FreehandPreviewFrameIntervalMilliseconds = 16;

    private double RegularBrushAreaPreviewInterval() =>
        _tool == ToolMode.Brush ? FreehandPreviewFrameIntervalMilliseconds
            : Math.Max(ShapeGradientPreviewIntervalMilliseconds, LargeFreehandPreviewMinimumIntervalMilliseconds(_freehandSamples.Count));

    private bool IsFreehandPreviewThrottled()
    {
        if (!_freehandDrawing) return false;
        if (_pencilStroke is { PreviewPoints.Count: > 1 })
            return Stopwatch.GetElapsedTime(_freehandPencilPreviewUpdatedAt).TotalMilliseconds
                < FreehandPreviewFrameIntervalMilliseconds;
        if (_freehandPressureBrush)
        {
            return IsBrushAreaPreviewBound
                && Stopwatch.GetElapsedTime(_shapeGradientPreviewUpdatedAt).TotalMilliseconds
                    < ShapeGradientPreviewIntervalMilliseconds;
        }
        if (_tool == ToolMode.Brush)
        {
            if (UsesRegularBrushAreaPreview() && IsBrushAreaPreviewBound)
                return Stopwatch.GetElapsedTime(_shapeGradientPreviewUpdatedAt).TotalMilliseconds
                    < RegularBrushAreaPreviewInterval();
            return _brushTrajectoryPreviewSampleCount > 1
                && _freehandSamples.Count > _brushTrajectoryPreviewSampleCount
                && Stopwatch.GetElapsedTime(_brushTrajectoryPreviewUpdatedAt).TotalMilliseconds
                    < FreehandPreviewFrameIntervalMilliseconds;
        }
        if (_freehandErasing)
        {
            return _brushTrajectoryPreviewSampleCount > 0
                && Stopwatch.GetElapsedTime(_brushTrajectoryPreviewUpdatedAt).TotalMilliseconds
                    < RegularBrushAreaPreviewInterval();
        }
        return false;
    }

    private (int Count, BrushShape? Shape, int Frequency, bool Continuous) _eraserSweepInput;
    private (PointF[][] Contours, PathBezierNode[][] Curves) _eraserSweep = ([], []);

    private void UpdateEraserSweep()
    {
        var shape = ActiveBrushShape();
        var input = (Count: _freehandSamples.Count, Shape: shape, Frequency: _drawSettings.BrushFrequency,
            Continuous: ActiveBrushContinuous());
        if (input == _eraserSweepInput) return;
        _eraserSweep = VectorScene.PrepareBrushEraserSweep(ProcessBrushPreviewTrajectory(), _freehandStrokeUnits,
            shape, input.Frequency, input.Continuous, _freehandBrushSmoothing, _freehandPencilWorldPerPixel);
        _eraserSweepInput = input;
    }

    private void UpdateEraserPreview()
    {
        if (_brushTrajectoryPreviewSampleCount == _freehandSamples.Count) return;
        _brushTrajectoryPreviewUpdatedAt = Stopwatch.GetTimestamp();
        UpdateEraserSweep();
        if (_eraserSweep.Contours.Length == 0) return;
        _brushTrajectoryPreviewSampleCount = _freehandSamples.Count;
        if (_eraserSweep.Curves.Length > 0)
            _stage.SetPressureInkPreview([_eraserSweep.Curves], _freehandColor);
        else
            _stage.SetFreehandPreview(_freehandSamples, _freehandColor, _freehandStrokeUnits,
                sweptOutline: _eraserSweep.Contours);
    }

    private bool KeepRegularBrushAreaPreview()
    {
        if (!IsBrushAreaPreviewBound) return false;
        _shapeGradientPreviewUpdatedAt = Stopwatch.GetTimestamp();
        return true;
    }

    private int[] BuildRegularBrushAreaPreview(VectorScene scene, BrushShape shape)
    {
        var trajectory = ProcessBrushPreviewTrajectory();
        scene.CreateEmpty(_scene.LayerCount, _scene.FrameCount);
        if (!ReferenceEquals(_brushSweepPreview?.Shape, shape))
            _brushSweepPreview = new BrushStrokeBuilder.TrajectoryPreview(shape);
        return BrushStrokeBuilder.AddStroke(
            scene,
            _scene.ActiveLayer,
            trajectory,
            _freehandStrokeUnits,
            _freehandColor,
            shape,
            _freehandBrushSmoothing,
            _freehandPencilWorldPerPixel,
            _drawSettings.BrushFrequency,
            continuous: true,
            trajectoryPrepared: true,
            preview: _brushSweepPreview,
            stablePointCount: _brushPreviewStablePointCount);
    }

    private int[] CommitPressureBrushPreview()
    {
        // Pointer-up can contain samples that have not reached the throttled preview yet.
        // Finish its mutable tail, then extract the displayed ink into editable geometry.
        if (_pressureInk is not null && UpdatePressureInkPreview())
        {
            return _pressureInk.Commit(_scene, _scene.ActiveLayer, _freehandColor);
        }
        if (!TryUpdateBrushAreaPreview(force: true)) return [];
        var outlineError = BrushStrokeBuilder.EditableOutlineError(_freehandPencilWorldPerPixel, _freehandStrokeUnits);
        return BrushStrokeBuilder.AddPreparedBrushStroke(_scene, _scene.ActiveLayer, _brushAreaPreviewStage,
            outlineError, smoothJoins: _freehandBrushSmoothing > 0);
    }

    private BrushStrokeBuilder.PressureInk? _pressureInk;

    private bool UpdatePressureInkPreview()
    {
        if (!_freehandPressureBrush || _materialEditor.GetGradientPaintForTarget(strokeTarget: false).Kind != GradientKind.Solid)
            return false;
        FreehandStrokeProcessor.UpdatePressurePreviewProfile(_pressureBrushSamples, _freehandStrokeUnits,
            _brushAreaPressureProfile, _brushAreaPressureDistances, _freehandPressureOptions);
        var profile = ProcessBrushPressurePreview();
        _pressureInk ??= new BrushStrokeBuilder.PressureInk(ActiveBrushShape());
        _pressureInk.Update(profile, _brushPreviewPressureStableCount, _freehandBrushSmoothing, _freehandPencilWorldPerPixel);
        ClearShapeGradientBrushPreview();
        _stage.SetPressureInkPreview(_pressureInk.Pieces, _freehandColor);
        return true;
    }

    private readonly List<PointF> _brushPreviewTrajectory = [];
    private int _brushPreviewStableSourceCount;
    private int _brushPreviewStablePointCount;
    private BrushStrokeBuilder.TrajectoryPreview? _brushSweepPreview;
    private readonly List<PressureBrushPoint> _brushPreviewPressureProfile = [];
    private int _brushPreviewPressureStableCount;
    private int _brushPreviewPressureSmoothing = -1;
    private int _brushPreviewPressureSealedCount;
    private BrushStrokeBuilder.PressurePreview? _brushPressureGeometry;

    private PressureBrushPoint[] ProcessBrushPressurePreview()
    {
        var smoothing = Math.Clamp(_freehandBrushSmoothing, 0, FreehandStrokeProcessor.MaximumBrushSmoothing);
        if (_brushPreviewPressureProfile.Count > _brushAreaPressureProfile.Count
            || _brushPreviewPressureSmoothing != smoothing)
        {
            _brushPreviewPressureProfile.Clear();
            _brushPreviewPressureStableCount = 0;
        }
        _brushPreviewPressureSmoothing = smoothing;
        var support = BrushStrokeBuilder.PressureSmoothingSupport(smoothing);
        var first = Math.Max(0, _brushPreviewPressureStableCount - support);
        var source = _brushAreaPressureProfile.GetRange(first, _brushAreaPressureProfile.Count - first);
        var tail = _freehandPressureBrush
            ? FreehandStrokeProcessor.SmoothPressureProfileSpatial(source, smoothing, _freehandPencilWorldPerPixel)
            : BrushStrokeBuilder.ProcessPressureTrajectory(source, smoothing);
        _brushPreviewPressureProfile.RemoveRange(_brushPreviewPressureStableCount,
            _brushPreviewPressureProfile.Count - _brushPreviewPressureStableCount);
        _brushPreviewPressureProfile.AddRange(tail.Skip(_brushPreviewPressureStableCount - first));
        _brushPreviewPressureStableCount = Math.Max(0, _brushAreaPressureProfile.Count - support - 1);
        var result = _brushPreviewPressureProfile.ToArray();
        var firstTapered = _freehandPressureOptions.ApplyEndTaper(result, _freehandStrokeUnits);
        _brushPreviewPressureStableCount = Math.Min(_brushPreviewPressureStableCount, firstTapered);
        return result;
    }

    private int[] BuildPressureBrushAreaPreview()
    {
        FreehandStrokeProcessor.UpdatePressurePreviewProfile(
            _pressureBrushSamples, _freehandStrokeUnits, _brushAreaPressureProfile, _brushAreaPressureDistances, _freehandPressureOptions);
        var profile = ProcessBrushPressurePreview();
        if (profile.Length == 0) return [];
        _brushPressureGeometry ??= new BrushStrokeBuilder.PressurePreview(ActiveBrushShape());
        // This scene contains one gesture only. Its union is built before fitting, rather
        // than repeatedly materializing and merging editable paths from preceding frames.
        var additions = _brushPressureGeometry.Build(
            _brushAreaPreviewStage, _scene.ActiveLayer, profile, _brushPreviewPressureStableCount,
            _freehandColor, _freehandBrushSmoothing, _freehandPencilWorldPerPixel);
        _brushPreviewPressureSealedCount = _brushPressureGeometry.SealedCount;
        return additions;
    }

    private PointF[] ProcessBrushPreviewTrajectory()
    {
        _brushPreviewTrajectory.RemoveRange(_brushPreviewStablePointCount,
            _brushPreviewTrajectory.Count - _brushPreviewStablePointCount);
        var stableSpanLength = BrushStrokeBuilder.TrajectoryFitSpan + BrushStrokeBuilder.TrajectoryLookAhead(_freehandBrushSmoothing);
        while (_freehandSamples.Count - _brushPreviewStableSourceCount >= stableSpanLength)
        {
            AppendSpan(_brushPreviewStableSourceCount);
            _brushPreviewStableSourceCount += BrushStrokeBuilder.TrajectoryFitSpan;
            _brushPreviewStablePointCount = _brushPreviewTrajectory.Count;
        }
        for (var first = _brushPreviewStableSourceCount; first < _freehandSamples.Count; first += BrushStrokeBuilder.TrajectoryFitSpan)
            AppendSpan(first);
        return _brushPreviewTrajectory.ToArray();

        void AppendSpan(int first)
        {
            foreach (var point in BrushStrokeBuilder.FitTrajectorySpan(
                _freehandSamples, first, _freehandBrushSmoothing, _freehandPencilWorldPerPixel))
            {
                if (_brushPreviewTrajectory.Count == 0 || _brushPreviewTrajectory[^1] != point)
                    _brushPreviewTrajectory.Add(point);
            }
        }
    }

    private void ClearBrushPreviewTrajectory()
    {
        _eraserSweepInput = default;
        _eraserSweep = ([], []);
        _brushPreviewTrajectory.Clear();
        _brushPreviewStableSourceCount = 0;
        _brushPreviewStablePointCount = 0;
        _brushSweepPreview = null;
        _brushPreviewPressureProfile.Clear();
        _brushPreviewPressureStableCount = 0;
        _brushPreviewPressureSmoothing = -1;
        _brushPreviewPressureSealedCount = 0;
        _brushPressureGeometry = null;
    }
}
