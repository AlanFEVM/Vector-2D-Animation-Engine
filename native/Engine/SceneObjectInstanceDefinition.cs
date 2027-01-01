using System.Numerics;

namespace VectorAnimationEngine;

internal readonly record struct InstancePositionKeyframe(int Frame, float X, float Y);

internal enum DrawingObjectPlaybackMode
{
    PlayOnce,
    Loop,
    HoldFrame
}

internal readonly record struct InstanceFrameState(
    bool Visible,
    float X,
    float Y,
    float Z,
    float RotationX,
    float RotationY,
    float RotationZ,
    float SkewX,
    float SkewY,
    float ScaleX,
    float ScaleY,
    float ScaleZ,
    decimal PlaybackFps,
    DrawingObjectPlaybackMode PlaybackMode,
    int HoldFrame)
{
    private readonly bool _hasStoredAlpha;
    private readonly float _storedAlpha;
    private readonly bool _hasStoredTintArgb;
    private readonly int _storedTintArgb;

    public DistortWarp? Distortion { get; init; }

    public SymbolFilters Filters { get; init; }

    public LayerBlendMode BlendMode { get; init; } = LayerBlendMode.Normal;

    public Vector3 RotationPivot { get; init; }

    public Vector3 ScalePivot { get; init; }

    public PointF Position => new(X, Y);

    // Zero-initialized structs come from project files written before appearance fields existed.
    public float Alpha
    {
        get => _hasStoredAlpha ? _storedAlpha : 1f;
        init
        {
            _storedAlpha = value;
            _hasStoredAlpha = true;
        }
    }

    public int TintArgb
    {
        get => _hasStoredTintArgb ? _storedTintArgb | unchecked((int)0xff000000) : unchecked((int)0xffffffff);
        init
        {
            _storedTintArgb = value | unchecked((int)0xff000000);
            _hasStoredTintArgb = true;
        }
    }
}

internal readonly record struct InstanceStateKeyframe(int Frame, InstanceFrameState State);

internal readonly record struct InstanceAnchorCompensation(
    InstanceFrameState BaseState,
    InstanceStateKeyframe[] StateKeyframes);

internal class DrawingObjectInstanceDefinition
{
    private readonly List<InstanceStateKeyframe> _stateKeyframes = [];
    private readonly IReadOnlyList<InstanceStateKeyframe> _stateKeyframeView;
    private decimal _playbackFps = 30m;
    private int _holdFrame;
    private DrawingObjectPlaybackMode _playbackMode = DrawingObjectPlaybackMode.PlayOnce;
    private float _alpha = 1f;
    private int _tintArgb = unchecked((int)0xffffffff);
    private SpatialOpticalMaterial? _opticalMaterialOverride;
    private SymbolFilters _filters;
    private LayerBlendMode _blendMode = LayerBlendMode.Normal;

    public DrawingObjectInstanceDefinition()
    {
        _stateKeyframeView = _stateKeyframes.AsReadOnly();
    }

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string DrawingObjectId { get; init; } = "";
    // Both direct inspector assignments and timeline edits can change a placement
    // without changing the source scene's geometry. Keep this stamp local to the
    // live instance. It is never persisted or shared with a clone.
    internal CompositionWatch? CompositionObserver;
    private long _stateRevision;
    internal long StateRevision
    {
        get => _stateRevision;
        private set { _stateRevision = value; CompositionObserver?.Invalidate(this); }
    }
    private string _sceneLayerId = "";
    private string _name = "Instance";
    private bool _editorHidden;
    private bool _editorLocked;
    private bool _visible = true;
    private float _x;
    private float _y;
    private float _z;
    private float _rotationX;
    private float _rotationY;
    private float _rotationZ;
    private float _skewX;
    private float _skewY;
    private float _scaleX = 1;
    private float _scaleY = 1;
    private float _scaleZ = 1;
    private Vector3 _rotationPivot;
    private Vector3 _scalePivot;
    private DistortWarp? _distortion;

    private void SetStateValue<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        StateRevision++;
    }

    public string SceneLayerId { get => _sceneLayerId; set => SetStateValue(ref _sceneLayerId, value); }
    public string Name { get => _name; set => SetStateValue(ref _name, value); }
    public bool EditorHidden { get => _editorHidden; set => SetStateValue(ref _editorHidden, value); }
    public bool EditorLocked { get => _editorLocked; set => SetStateValue(ref _editorLocked, value); }
    public bool Visible { get => _visible; set => SetStateValue(ref _visible, value); }
    public float X { get => _x; set => SetStateValue(ref _x, value); }
    public float Y { get => _y; set => SetStateValue(ref _y, value); }
    public float Z { get => _z; set => SetStateValue(ref _z, value); }
    public float RotationX { get => _rotationX; set => SetStateValue(ref _rotationX, value); }
    public float RotationY { get => _rotationY; set => SetStateValue(ref _rotationY, value); }
    public float RotationZ { get => _rotationZ; set => SetStateValue(ref _rotationZ, value); }
    public float SkewX { get => _skewX; set => SetStateValue(ref _skewX, value); }
    public float SkewY { get => _skewY; set => SetStateValue(ref _skewY, value); }
    public float ScaleX { get => _scaleX; set => SetStateValue(ref _scaleX, value); }
    public float ScaleY { get => _scaleY; set => SetStateValue(ref _scaleY, value); }
    public float ScaleZ { get => _scaleZ; set => SetStateValue(ref _scaleZ, value); }
    public Vector3 RotationPivot { get => _rotationPivot; set => SetStateValue(ref _rotationPivot, value); }
    public Vector3 ScalePivot { get => _scalePivot; set => SetStateValue(ref _scalePivot, value); }
    public DistortWarp? Distortion { get => _distortion; set { _distortion = value; StateRevision++; } }
    public SymbolFilters Filters
    {
        get => _filters;
        set
        {
            if (!value.IsValid) throw new ArgumentOutOfRangeException(nameof(value));
            _filters = value;
            StateRevision++;
        }
    }
    public float Alpha
    {
        get => _alpha;
        set => SetStateValue(ref _alpha, float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f);
    }
    public LayerBlendMode BlendMode
    {
        get => _blendMode;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            SetStateValue(ref _blendMode, value);
        }
    }
    public int TintArgb
    {
        get => _tintArgb;
        set => SetStateValue(ref _tintArgb, value | unchecked((int)0xff000000));
    }
    public SpatialOpticalMaterial? OpticalMaterialOverride
    {
        get => _opticalMaterialOverride;
        set
        {
            if (value is { IsValid: false }) throw new ArgumentOutOfRangeException(nameof(value));
            SetStateValue(ref _opticalMaterialOverride, value);
        }
    }
    public decimal PlaybackFps
    {
        get => _playbackFps;
        set => SetStateValue(ref _playbackFps, Math.Clamp(value, 1m, 120m));
    }
    public DrawingObjectPlaybackMode PlaybackMode
    {
        get => _playbackMode;
        set => SetStateValue(ref _playbackMode, Enum.IsDefined(value) ? value : DrawingObjectPlaybackMode.PlayOnce);
    }
    public int HoldFrame
    {
        get => _holdFrame;
        set => SetStateValue(ref _holdFrame, Math.Max(0, value));
    }
    public IReadOnlyList<InstanceStateKeyframe> StateKeyframes => _stateKeyframeView;
    public IReadOnlyList<InstancePositionKeyframe> PositionKeyframes => _stateKeyframes
        .Select(keyframe => new InstancePositionKeyframe(keyframe.Frame, keyframe.State.X, keyframe.State.Y))
        .ToArray();

    internal DrawingObjectInstanceDefinition Clone()
    {
        var clone = new DrawingObjectInstanceDefinition
        {
            Id = Id,
            DrawingObjectId = DrawingObjectId,
            SceneLayerId = SceneLayerId,
            Name = Name,
            EditorHidden = EditorHidden,
            EditorLocked = EditorLocked,
            Visible = Visible,
            X = X,
            Y = Y,
            Z = Z,
            RotationX = RotationX,
            RotationY = RotationY,
            RotationZ = RotationZ,
            SkewX = SkewX,
            SkewY = SkewY,
            ScaleX = ScaleX,
            ScaleY = ScaleY,
            ScaleZ = ScaleZ,
            RotationPivot = RotationPivot,
            ScalePivot = ScalePivot,
            Distortion = Distortion?.DeepClone(),
            Alpha = Alpha,
            TintArgb = TintArgb,
            Filters = Filters,
            BlendMode = BlendMode,
            OpticalMaterialOverride = OpticalMaterialOverride,
            PlaybackFps = PlaybackFps,
            PlaybackMode = PlaybackMode,
            HoldFrame = HoldFrame
        };
        // The private list is already normalized, sorted and unique. Import
        // validation and sorting are unnecessary when copying a live instance.
        clone._stateKeyframes.EnsureCapacity(_stateKeyframes.Count);
        foreach (var key in _stateKeyframes)
            clone._stateKeyframes.Add(new(key.Frame, CopyKeyState(key.State)));
        return clone;
    }

    private static InstanceFrameState CopyKeyState(InstanceFrameState state) =>
        state.Distortion is { } warp ? state with { Distortion = warp.DeepClone() } : state;

    // History must distinguish an absent key on a held exposure from an
    // explicit key whose value happens to equal the preceding state.
    internal InstanceFrameState? CaptureExplicitState(int frame)
    {
        if (frame == 0) return BaseState();
        var index = LowerBoundStateKeyframe(frame);
        return index < _stateKeyframes.Count && _stateKeyframes[index].Frame == frame
            ? CopyKeyState(_stateKeyframes[index].State) : null;
    }

    internal int ResolvePlaybackFrame(int parentFrame, decimal parentFps, int sourceFrameCount)
    {
        return ResolvePlaybackFrame(parentFrame, parentFps, sourceFrameCount, EvaluateState(parentFrame));
    }

    internal static int ResolvePlaybackFrame(
        int parentFrame,
        decimal parentFps,
        int sourceFrameCount,
        InstanceFrameState state)
    {
        var frameCount = Math.Max(1, sourceFrameCount);
        if (state.PlaybackMode == DrawingObjectPlaybackMode.HoldFrame)
        {
            return Math.Min(state.HoldFrame, frameCount - 1);
        }

        var playbackFps = Math.Clamp(state.PlaybackFps, 1m, 120m);
        var scaledFrame = (int)Math.Min(
            int.MaxValue,
            Math.Floor(Math.Max(0, parentFrame) * playbackFps / Math.Max(1m, parentFps)));
        return state.PlaybackMode == DrawingObjectPlaybackMode.Loop
            ? scaledFrame % frameCount
            : Math.Min(scaledFrame, frameCount - 1);
    }

    public InstanceFrameState EvaluateState(int frame)
    {
        frame = Math.Max(0, frame);
        var index = LowerBoundStateKeyframe(frame);
        if (index >= _stateKeyframes.Count || _stateKeyframes[index].Frame != frame) index--;
        return index >= 0 ? _stateKeyframes[index].State : BaseState();
    }

    public PointF EvaluatePosition(int frame) => EvaluateState(frame).Position;

    internal bool SetStateAtFrame(int frame, InstanceFrameState state)
    {
        frame = Math.Max(0, frame);
        if (!TryNormalizeState(state, out var normalized)) return false;
        if (frame == 0)
        {
            var changed = BaseState() != normalized;
            ApplyBaseState(normalized);
            return changed;
        }

        var index = LowerBoundStateKeyframe(frame);
        var next = new InstanceStateKeyframe(frame, normalized);
        if (index < _stateKeyframes.Count && _stateKeyframes[index].Frame == frame)
        {
            if (_stateKeyframes[index] == next) return false;
            _stateKeyframes[index] = next;
            StateRevision++;
            return true;
        }

        _stateKeyframes.Insert(index, next);
        StateRevision++;
        return true;
    }

    internal bool SetPositionAtFrame(int frame, PointF position)
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) return false;
        return SetStateAtFrame(frame, EvaluateState(frame) with { X = position.X, Y = position.Y });
    }

    internal bool RemoveStateKeyframe(int frame)
    {
        if (frame <= 0) return false;
        var index = LowerBoundStateKeyframe(frame);
        if (index >= _stateKeyframes.Count || _stateKeyframes[index].Frame != frame) return false;
        _stateKeyframes.RemoveAt(index);
        StateRevision++;
        return true;
    }

    internal bool RemovePositionKeyframe(int frame) => RemoveStateKeyframe(frame);

    internal void InsertStateFrames(int frame, int count)
    {
        if (frame < 0 || count <= 0) return;
        for (var index = _stateKeyframes.Count - 1; index >= 0; index--)
        {
            var keyframe = _stateKeyframes[index];
            if (keyframe.Frame <= frame) break;
            _stateKeyframes[index] = keyframe with { Frame = keyframe.Frame + count };
            StateRevision++;
        }
    }

    internal void InsertPositionFrames(int frame, int count) => InsertStateFrames(frame, count);

    internal void RemoveStateFrames(int frame, int count)
    {
        if (frame < 0 || count <= 0 || _stateKeyframes.Count == 0) return;
        StateRevision++;
        var removeEnd = frame + count;
        var continuationIndex = LowerBoundStateKeyframe(removeEnd + 1) - 1;
        var preserveContinuation = continuationIndex >= 0
            && _stateKeyframes[continuationIndex].Frame >= frame
            && _stateKeyframes[continuationIndex].Frame < removeEnd;
        var continuation = preserveContinuation ? _stateKeyframes[continuationIndex].State : default;

        for (var index = _stateKeyframes.Count - 1; index >= 0; index--)
        {
            var keyframe = _stateKeyframes[index];
            if (keyframe.Frame >= removeEnd)
            {
                _stateKeyframes[index] = keyframe with { Frame = keyframe.Frame - count };
            }
            else if (keyframe.Frame >= frame)
            {
                _stateKeyframes.RemoveAt(index);
            }
        }

        if (_stateKeyframes.Count > 0 && _stateKeyframes[0].Frame == 0)
        {
            ApplyBaseState(_stateKeyframes[0].State);
            _stateKeyframes.RemoveAt(0);
        }

        if (preserveContinuation) SetStateAtFrame(frame, continuation);
    }

    internal void RemovePositionFrames(int frame, int count) => RemoveStateFrames(frame, count);

    internal void RestoreStateKeyframes(IEnumerable<InstanceStateKeyframe>? keyframes)
    {
        var restored = keyframes?.ToArray();
        if (restored is not null && restored.Any(keyframe => !Enum.IsDefined(keyframe.State.BlendMode)))
        {
            throw new ArgumentOutOfRangeException(nameof(keyframes), "An instance state blend mode is invalid.");
        }
        _stateKeyframes.Clear();
        StateRevision++;
        if (restored is null) return;
        foreach (var keyframe in restored
                     .Where(item => item.Frame >= 0 && TryNormalizeState(item.State, out _))
                     .GroupBy(item => item.Frame)
                     .Select(group => group.Last())
                     .OrderBy(item => item.Frame))
        {
            TryNormalizeState(keyframe.State, out var state);
            if (keyframe.Frame == 0) ApplyBaseState(state);
            else _stateKeyframes.Add(new InstanceStateKeyframe(keyframe.Frame, state));
        }
    }

    internal void RestorePositionKeyframes(IEnumerable<InstancePositionKeyframe>? keyframes)
    {
        if (keyframes is null) return;
        foreach (var keyframe in keyframes
                     .Where(item => item.Frame >= 0 && float.IsFinite(item.X) && float.IsFinite(item.Y))
                     .GroupBy(item => item.Frame)
                     .Select(group => group.Last())
                     .OrderBy(item => item.Frame))
        {
            SetPositionAtFrame(keyframe.Frame, new PointF(keyframe.X, keyframe.Y));
        }
    }

    internal bool TryPlanAnchorCompensation(PointF sourceDelta, out InstanceAnchorCompensation compensation)
    {
        compensation = default;
        if (!TryCompensateState(BaseState(), sourceDelta, out var baseState)) return false;

        var keyframes = new InstanceStateKeyframe[_stateKeyframes.Count];
        for (var index = 0; index < _stateKeyframes.Count; index++)
        {
            var keyframe = _stateKeyframes[index];
            if (!TryCompensateState(keyframe.State, sourceDelta, out var state)) return false;
            keyframes[index] = keyframe with { State = state };
        }

        compensation = new InstanceAnchorCompensation(baseState, keyframes);
        return true;
    }

    internal void ApplyAnchorCompensation(InstanceAnchorCompensation compensation)
    {
        ApplyBaseState(compensation.BaseState);
        _stateKeyframes.Clear();
        _stateKeyframes.AddRange(compensation.StateKeyframes);
        StateRevision++;
    }

    internal static Matrix3x2 CreateLinearTransform(InstanceFrameState state)
    {
        return Matrix3x2.CreateScale(state.ScaleX, state.ScaleY)
            * Matrix3x2.CreateSkew(state.SkewX * MathF.PI / 180f, state.SkewY * MathF.PI / 180f)
            * Matrix3x2.CreateRotation(state.RotationZ * MathF.PI / 180f);
    }

    internal static Matrix3x2 CreatePlanarTransform(InstanceFrameState state)
    {
        var translation = Matrix3x2.CreateTranslation(state.X, state.Y);
        var scalePivot = new Vector2(state.ScalePivot.X, state.ScalePivot.Y);
        var rotationPivot = new Vector2(state.RotationPivot.X, state.RotationPivot.Y);
        if (scalePivot == Vector2.Zero && rotationPivot == Vector2.Zero)
        {
            return CreateLinearTransform(state) * translation;
        }

        return Matrix3x2.CreateTranslation(-scalePivot)
            * Matrix3x2.CreateScale(state.ScaleX, state.ScaleY)
            * Matrix3x2.CreateTranslation(scalePivot)
            * Matrix3x2.CreateSkew(state.SkewX * MathF.PI / 180f, state.SkewY * MathF.PI / 180f)
            * Matrix3x2.CreateTranslation(-rotationPivot)
            * Matrix3x2.CreateRotation(state.RotationZ * MathF.PI / 180f)
            * Matrix3x2.CreateTranslation(rotationPivot)
            * translation;
    }

    internal static Matrix4x4 CreateSpatialLinearTransform(InstanceFrameState state)
    {
        return Matrix4x4.CreateScale(state.ScaleX, state.ScaleY, state.ScaleZ)
            * Lift(Matrix3x2.CreateSkew(
                state.SkewX * MathF.PI / 180f,
                state.SkewY * MathF.PI / 180f))
            * CreateSpatialRotation(state);
    }

    internal static Matrix4x4 CreateSpatialTransform(InstanceFrameState state)
    {
        var translation = Matrix4x4.CreateTranslation(state.X, state.Y, state.Z);
        if (state.ScalePivot == Vector3.Zero && state.RotationPivot == Vector3.Zero)
        {
            return CreateSpatialLinearTransform(state) * translation;
        }

        return Matrix4x4.CreateTranslation(-state.ScalePivot)
            * Matrix4x4.CreateScale(state.ScaleX, state.ScaleY, state.ScaleZ)
            * Matrix4x4.CreateTranslation(state.ScalePivot)
            * Lift(Matrix3x2.CreateSkew(
                state.SkewX * MathF.PI / 180f,
                state.SkewY * MathF.PI / 180f))
            * Matrix4x4.CreateTranslation(-state.RotationPivot)
            * CreateSpatialRotation(state)
            * Matrix4x4.CreateTranslation(state.RotationPivot)
            * translation;
    }

    internal static Vector3 RotationPivotScenePosition(InstanceFrameState state)
    {
        return state.RotationPivot + new Vector3(state.X, state.Y, state.Z);
    }

    internal static Vector3 ScalePivotScenePosition(InstanceFrameState state)
    {
        var postScaleTransform = Lift(Matrix3x2.CreateSkew(
                state.SkewX * MathF.PI / 180f,
                state.SkewY * MathF.PI / 180f))
            * Matrix4x4.CreateTranslation(-state.RotationPivot)
            * CreateSpatialRotation(state)
            * Matrix4x4.CreateTranslation(state.RotationPivot)
            * Matrix4x4.CreateTranslation(state.X, state.Y, state.Z);
        return Vector3.Transform(state.ScalePivot, postScaleTransform);
    }

    internal static InstanceFrameState PreserveSpatialTransformForPivotChange(
        InstanceFrameState previous,
        InstanceFrameState next)
    {
        var previousTranslation = CreateSpatialTransform(previous).Translation;
        var nextTranslation = CreateSpatialTransform(next).Translation;
        var compensation = previousTranslation - nextTranslation;
        if (!Finite(compensation)) return previous;
        return next with
        {
            X = next.X + compensation.X,
            Y = next.Y + compensation.Y,
            Z = next.Z + compensation.Z
        };
    }

    internal static InstanceFrameState InterpolateState(
        InstanceFrameState source,
        InstanceFrameState target,
        float progress)
    {
        if (!float.IsFinite(progress) || progress <= 0) return source;
        if (progress >= 1) return target;

        return source with
        {
            X = Lerp(source.X, target.X, progress),
            Y = Lerp(source.Y, target.Y, progress),
            Z = Lerp(source.Z, target.Z, progress),
            RotationX = LerpAngle(source.RotationX, target.RotationX, progress),
            RotationY = LerpAngle(source.RotationY, target.RotationY, progress),
            RotationZ = LerpAngle(source.RotationZ, target.RotationZ, progress),
            SkewX = Lerp(source.SkewX, target.SkewX, progress),
            SkewY = Lerp(source.SkewY, target.SkewY, progress),
            ScaleX = Lerp(source.ScaleX, target.ScaleX, progress),
            ScaleY = Lerp(source.ScaleY, target.ScaleY, progress),
            ScaleZ = Lerp(source.ScaleZ, target.ScaleZ, progress),
            RotationPivot = Vector3.Lerp(source.RotationPivot, target.RotationPivot, progress),
            ScalePivot = Vector3.Lerp(source.ScalePivot, target.ScalePivot, progress),
            Alpha = Lerp(source.Alpha, target.Alpha, progress),
            TintArgb = LerpArgb(source.TintArgb, target.TintArgb, progress),
            Filters = source.Filters.InterpolateAppearance(target.Filters, progress),
            BlendMode = source.BlendMode,
            Distortion = source.Distortion?.DeepClone()
        };
    }

    private static float Lerp(float source, float target, float progress) =>
        source + (target - source) * progress;

    private static float LerpAngle(float source, float target, float progress)
    {
        var delta = (target - source) % 360f;
        if (delta > 180f) delta -= 360f;
        else if (delta < -180f) delta += 360f;
        return source + delta * progress;
    }

    private static int LerpArgb(int sourceArgb, int targetArgb, float progress)
    {
        var source = Color.FromArgb(sourceArgb);
        var target = Color.FromArgb(targetArgb);
        return Color.FromArgb(
            255,
            (int)MathF.Round(Lerp(source.R, target.R, progress)),
            (int)MathF.Round(Lerp(source.G, target.G, progress)),
            (int)MathF.Round(Lerp(source.B, target.B, progress))).ToArgb();
    }

    private InstanceFrameState BaseState()
    {
        return new InstanceFrameState(
            Visible,
            X,
            Y,
            Z,
            RotationX,
            RotationY,
            RotationZ,
            SkewX,
            SkewY,
            ScaleX,
            ScaleY,
            ScaleZ,
            PlaybackFps,
            PlaybackMode,
            HoldFrame)
        {
            Alpha = Alpha,
            TintArgb = TintArgb,
            Filters = Filters,
            BlendMode = BlendMode,
            RotationPivot = RotationPivot,
            ScalePivot = ScalePivot,
            Distortion = Distortion?.DeepClone()
        };
    }

    private void ApplyBaseState(InstanceFrameState state)
    {
        Visible = state.Visible;
        X = state.X;
        Y = state.Y;
        Z = state.Z;
        RotationX = state.RotationX;
        RotationY = state.RotationY;
        RotationZ = state.RotationZ;
        SkewX = state.SkewX;
        SkewY = state.SkewY;
        ScaleX = state.ScaleX;
        ScaleY = state.ScaleY;
        ScaleZ = state.ScaleZ;
        RotationPivot = state.RotationPivot;
        ScalePivot = state.ScalePivot;
        Distortion = state.Distortion?.DeepClone();
        Alpha = state.Alpha;
        TintArgb = state.TintArgb;
        Filters = state.Filters;
        BlendMode = state.BlendMode;
        PlaybackFps = state.PlaybackFps;
        PlaybackMode = state.PlaybackMode;
        HoldFrame = state.HoldFrame;
    }

    private static bool TryNormalizeState(InstanceFrameState state, out InstanceFrameState normalized)
    {
        normalized = state;
        if (!float.IsFinite(state.X)
            || !float.IsFinite(state.Y)
            || !float.IsFinite(state.Z)
            || !float.IsFinite(state.RotationX)
            || !float.IsFinite(state.RotationY)
            || !float.IsFinite(state.RotationZ)
            || !float.IsFinite(state.SkewX)
            || !float.IsFinite(state.SkewY)
            || !float.IsFinite(state.ScaleX)
            || !float.IsFinite(state.ScaleY)
            || !float.IsFinite(state.ScaleZ)
            || !Finite(state.RotationPivot)
            || !Finite(state.ScalePivot)
            || !float.IsFinite(state.Alpha)
            || !state.Filters.IsValid
            || !Enum.IsDefined(state.BlendMode)
            || state.Distortion is { IsValid: false })
        {
            return false;
        }

        normalized = state with
        {
            Alpha = Math.Clamp(state.Alpha, 0f, 1f),
            TintArgb = state.TintArgb | unchecked((int)0xff000000),
            PlaybackFps = Math.Clamp(state.PlaybackFps, 1m, 120m),
            PlaybackMode = Enum.IsDefined(state.PlaybackMode) ? state.PlaybackMode : DrawingObjectPlaybackMode.PlayOnce,
            HoldFrame = Math.Max(0, state.HoldFrame),
            Distortion = state.Distortion?.DeepClone()
        };
        return true;
    }

    private static bool TryCompensateState(
        InstanceFrameState state,
        PointF sourceDelta,
        out InstanceFrameState compensated)
    {
        var offset = Vector2.Transform(
            new Vector2(sourceDelta.X, sourceDelta.Y),
            CreateLinearTransform(state));
        var x = state.X + offset.X;
        var y = state.Y + offset.Y;
        compensated = state with { X = x, Y = y };
        return float.IsFinite(x) && float.IsFinite(y);
    }

    private static Matrix4x4 CreateSpatialRotation(InstanceFrameState state)
    {
        return Matrix4x4.CreateRotationZ(state.RotationZ * MathF.PI / 180f)
            * Matrix4x4.CreateRotationX(state.RotationX * MathF.PI / 180f)
            * Matrix4x4.CreateRotationY(state.RotationY * MathF.PI / 180f);
    }

    private static Matrix4x4 Lift(Matrix3x2 transform)
    {
        return new Matrix4x4(
            transform.M11, transform.M12, 0, 0,
            transform.M21, transform.M22, 0, 0,
            0, 0, 1, 0,
            transform.M31, transform.M32, 0, 1);
    }

    private static bool Finite(Vector3 value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }

    private int LowerBoundStateKeyframe(int frame)
    {
        var low = 0;
        var high = _stateKeyframes.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (_stateKeyframes[middle].Frame < frame) low = middle + 1;
            else high = middle;
        }

        return low;
    }
}

internal sealed class SceneObjectInstanceDefinition : DrawingObjectInstanceDefinition;
