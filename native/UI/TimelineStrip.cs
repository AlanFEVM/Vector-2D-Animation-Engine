using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal readonly record struct TimelineFrameCell(string TrackId, int Frame);

internal enum TimelineFrameTransformMode : byte
{
    None,
    Move,
    ScaleLeft,
    ScaleRight,
    ScaleTop,
    ScaleBottom,
    ScaleTopLeft,
    ScaleTopRight,
    ScaleBottomRight,
    ScaleBottomLeft
}

internal readonly record struct TimelineFrameSelectionBounds(
    int FirstFrame,
    int LastFrame,
    int FirstTrackPosition,
    int LastTrackPosition)
{
    public int FrameCount => Math.Max(0, LastFrame - FirstFrame + 1);
    public int TrackCount => Math.Max(0, LastTrackPosition - FirstTrackPosition + 1);
}

internal readonly record struct TimelineFrameTransformCell(
    TimelineFrameCell Source,
    TimelineFrameCell Destination);

internal sealed class TimelineFrameTransformRequestedEventArgs(
    TimelineFrameTransformMode mode,
    IReadOnlyList<TimelineFrameTransformCell> cells) : EventArgs
{
    public TimelineFrameTransformMode Mode { get; } = mode;
    public IReadOnlyList<TimelineFrameTransformCell> Cells { get; } = cells;
}

internal readonly record struct TimelineTweenSelection(string TrackId, int StartFrame, int EndFrame);

internal sealed record TimelineSelectionSnapshot(
    TimelineFrameCell[] FrameCells,
    TimelineFrameCell? FrameAnchor,
    string? ActiveTrackId,
    string[] SelectedLayerTrackIds,
    string? LayerAnchorTrackId);

internal enum TimelineCommand
{
    CopyFrames,
    PasteFrames,
    ReverseFrames,
    InsertFrames,
    DeleteFrames,
    InsertKeyframes,
    InsertBlankKeyframes,
    ConvertToKeyframes,
    ConvertToBlankKeyframes,
    ClearFrames,
    ClearKeyframes,
    ClassicTween,
    ShapeTween,
    RemoveTween
}

internal enum TimelineFeedbackMotion : byte
{
    Outline,
    Sweep,
    Expand,
    Contract,
    Pulse,
    Ring,
    Fade,
    Flow,
    Morph,
    Dissolve,
    Reverse
}

internal readonly record struct TimelineFeedbackStyle(
    TimelineFeedbackMotion Motion,
    Color Color,
    int DurationMilliseconds);

internal enum TimelineLayerFeedbackKind : byte
{
    Add,
    Remove
}

internal readonly record struct TimelineLayerFeedbackStyle(Color Color, int DurationMilliseconds);

internal sealed class TimelineCommandRequestedEventArgs(
    TimelineCommand command,
    IReadOnlyList<TimelineFrameCell> cells) : EventArgs
{
    public TimelineCommand Command { get; } = command;
    public IReadOnlyList<TimelineFrameCell> Cells { get; } = cells;
}

internal enum TimelineLayerDropPlacement : byte
{
    Before,
    After,
    Inside,
    Mask
}

internal sealed class TimelineLayerMoveRequestedEventArgs(
    string trackId,
    string targetTrackId,
    TimelineLayerDropPlacement placement,
    bool moveOutOfMask = false) : EventArgs
{
    public string TrackId { get; } = trackId;
    public string TargetTrackId { get; } = targetTrackId;
    public TimelineLayerDropPlacement Placement { get; } = placement;
    public bool MoveOutOfMask { get; } = moveOutOfMask;
}

internal sealed class TimelineOnionSkinRangeChangedEventArgs(int previousFrames, int nextFrames) : EventArgs
{
    public int PreviousFrames { get; } = previousFrames;
    public int NextFrames { get; } = nextFrames;
}

internal sealed class TimelineMotionTrackRangeChangedEventArgs(int firstFrame, int lastFrame) : EventArgs
{
    public int FirstFrame { get; } = firstFrame;
    public int LastFrame { get; } = lastFrame;
}

internal enum TimelineOnionSkinRangeHandle : byte
{
    None,
    Previous,
    Next
}

internal sealed partial class TimelineStrip : Control
{
    private enum HeaderCommand : byte
    {
        None,
        AddLayer,
        AddFolderLayer,
        Solo,
        All,
        AllVisibility,
        AllLocks,
        AllOutlines
    }

    private readonly record struct TimelineLayerVisualSnapshot(
        string TrackId,
        int VisiblePosition,
        string Name,
        Color Color);

    private readonly record struct TimelineLayerFeedbackTarget(
        TimelineLayerFeedbackKind Kind,
        TimelineLayerVisualSnapshot Snapshot);

    private const int PreferredGutterWidth = 360;
    private const int CameraHeaderAnchorWidth = 232;
    private const int MinimumGutterWidth = 176;

    /// <summary>Widest the layer-name column may be dragged, so long names stop being cut off.</summary>
    private const int MaximumGutterWidth = 560;

    /// <summary>Half-width of the grab strip around the gutter's right edge, in logical pixels.</summary>
    private const int GutterSplitterGrabLogical = 4;
    private const int RulerBandLogicalHeight = 16;
    private int RulerBandHeight => ScaleTimelineMetric(RulerBandLogicalHeight);
    private int RulerHeight => RulerBandHeight * 2;
    private const int RowHeight = 28;
    private const int LowRowHeight = 22;
    private const int HighRowHeight = 34;
    private const int FrameCellWidth = 14;
    internal const int MinimumFrameCellWidth = 8;
    internal const int MaximumFrameCellWidth = 32;
    private const int HorizontalScrollHeight = 16;
    private const int HorizontalScrollArrowWidth = 15;
    private const int VisibilityColumnWidth = 30;
    private const int LockColumnWidth = 24;
    private const int OutlineColumnWidth = 24;
    private const int LockColumnRight = VisibilityColumnWidth + LockColumnWidth;
    private const int LayerControlsWidth = LockColumnRight + OutlineColumnWidth;
    private const int AddLayerButtonWidth = 26;
    private const int SoloButtonWidth = 28;
    private const int AllButtonWidth = 28;

    /// <summary>Ceiling for the accelerated edge scroll that runs during a keyframe drag, per tick.</summary>
    private const int MaximumFrameDragScrollFrames = 4;
    private const int MaximumFrameDragScrollTracks = 2;
    private static readonly TimelineFrameTransformMode[] FrameTransformHandleModes =
    [
        TimelineFrameTransformMode.ScaleTopLeft,
        TimelineFrameTransformMode.ScaleTopRight,
        TimelineFrameTransformMode.ScaleBottomRight,
        TimelineFrameTransformMode.ScaleBottomLeft,
        TimelineFrameTransformMode.ScaleLeft,
        TimelineFrameTransformMode.ScaleRight
    ];

    private ITimelineContext _context = null!;
    private AnimationTimeline _timeline = null!;
    private VectorScene? _vectorScene;
    private DrawingObjectDefinition? _drawingObjectDefinition;
    private SceneDefinition? _sceneDefinition;
    private string? _activeTrackId;
    private bool _draggingPlayhead;
    private bool _draggingFrameSelection;
    private TimelineFrameCell? _frameSelectionDragEnd;
    private bool _frameSelectionNotificationPending;
    private bool _frameSelectionFramePending;
    private bool _draggingFrameTransform;
    private bool _draggingLayer;
    private Rectangle _layerDragThreshold;
    private bool _draggingHorizontalScroll;
    private bool _horizontalScrollHovered;
    private TimelineOnionSkinRangeHandle _draggingOnionSkinRangeHandle;
    private TimelineOnionSkinRangeHandle _hoveredOnionSkinRangeHandle;
    private HeaderCommand _hoveredHeaderCommand;
    private int _horizontalScrollDragOffset;
    private int _currentFrame;
    private int _startFrame;
    private int _endFrame;
    private int _knownFrameCount;
    private int _frameCellWidth = FrameCellWidth;
    private int _rowHeight = RowHeight;
    private TimelineFrameHeightPreset _frameHeightPreset = TimelineFrameHeightPreset.Medium;
    private TimelineExposureColorMode _exposureColorMode;
    private Color _customExposureColor;
    private bool _showExposureOutline = true;
    private int _firstVisibleFrame;
    private int _firstVisibleTrack;
    private int _wheelRemainder;
    private bool _wheelScrollsFrames;
    private int _hoverFrame = -1;
    private int _hoverTrack = -1;
    private bool _hoveringLayerGutter;
    private TimelineFrameTransformMode _hoveredFrameTransformHandle;
    private int _layerDropTrack = -1;
    private TimelineLayerDropPlacement _layerDropPlacement;
    private bool _draggingHeightResize;
    private bool _heightResizePinnedToLastLayer;

    /// <summary>Operator-chosen width of the layer-name column; starts at the preferred width.</summary>
    private int _gutterWidth = PreferredGutterWidth;
    private bool _draggingGutterSplitter;
    private int _gutterSplitterStartWidth;
    private int _gutterSplitterStartX;
    private bool _hoveringGutterSplitter;
    private readonly System.Windows.Forms.Timer _frameSelectionAutoScrollTimer = new() { Interval = 80 };
    private Point _frameSelectionPointer;
    private Point _frameTransformPointer;
    private readonly System.Windows.Forms.Timer _frameWidthCommitTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer _commandFeedbackTimer = new() { Interval = 16 };
    private TimelineCommand? _commandFeedback;
    private TimelineFrameCell[] _commandFeedbackCells = [];
    private long _commandFeedbackStartedMilliseconds;
    private readonly System.Windows.Forms.Timer _layerFeedbackTimer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _layerDragScrollTimer = new() { Interval = 33 };
    private readonly System.Windows.Forms.Timer _editingHighlightTimer = new() { Interval = 33 };
    private bool _simpleSelectionHighlightEnabled;
    private long _editingHighlightTimestamp;
    private float _editingHighlightPhase;
    private readonly SvgIconBitmapCache _headerIconCache = new();
    private (Cursor Cursor, StageControl.FillCursorHandle Handle)? _blackArrow;
    private (Cursor Cursor, StageControl.FillCursorHandle Handle)? _blackArrowMove;
    private int _blackArrowDpi;
    private Cursor BlackArrowCursor => _blackArrow?.Cursor ?? Cursors.Default;
    private Cursor BlackArrowMoveCursor => (_blackArrowMove ??= StageControl.CreateSelectionArrowCursor(
        whiteArrow: false, StageControl.SelectionArrowCursorFeedback.Move, DeviceDpi)).Cursor;
    private readonly PointF[] _playheadHandlePoints = new PointF[5];
    private TimelineLayerFeedbackTarget[] _layerFeedbackTargets = [];
    private TimelineLayerVisualSnapshot[] _knownLayerVisuals = [];
    private string[] _knownTrackStructureIds = [];
    private readonly List<int> _visibleTrackIndicesCache = [];
    private int[] _visibleTrackPositionsCache = [];
    private int[] _trackLayerIndicesCache = [];
    private int[] _layerDisplayDepthsCache = [];
    private bool[] _layerHasMaskContentCache = [];
    private readonly Dictionary<string, int> _trackIndicesByIdCache = new(StringComparer.Ordinal);
    private bool _timelineStructureCacheDirty = true;
    private long _layerFeedbackStartedMilliseconds;
    private readonly HashSet<string> _layerDragTrackIds = new(StringComparer.Ordinal);
    private int _layerDragPointerY;
    private bool _layerDragPreviewValid;
    private bool _isPlaying;
    private bool _suppressActiveLayerChanged;
    private HashSet<TimelineFrameCell> _selectedFrameCells = [];
    private readonly HashSet<string> _selectedLayerTrackIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedFolderLayerIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedMaskLayerIds = new(StringComparer.Ordinal);
    private TimelineFrameCell? _selectionAnchor;
    private TimelineFrameTransformMode _frameTransformMode;
    private int _frameTransformStartFrame;
    private int _frameTransformStartTrackPosition;
    private TimelineFrameSelectionBounds _frameTransformOriginalBounds;
    private TimelineFrameSelectionBounds _frameTransformPreviewBounds;
    private bool _frameTransformChanged;
    private TimelineFrameCell[] _frameTransformSourceCells = [];
    private string[] _frameTransformVisibleTrackIds = [];
    private IReadOnlyList<TimelineFrameTransformCell> _frameTransformPairs = [];
    private HashSet<TimelineFrameCell> _frameTransformPreviewCells = [];
    private TimelineFrameSelectionBounds? _selectionBounds;
    private TimelineFrameSelectionBounds? _previewBounds;
    private TimelineTweenSelection? _selectedTween;
    private string? _layerSelectionAnchorTrackId;
    private string? _draggedLayerTrackId;
    private Point? _groupDisclosureClickLocation;
    private long _groupDisclosureClickTick;
    private readonly AnimatedContextMenuStrip _layerContextMenu = new();
    private readonly AnimatedContextMenuStrip _frameContextMenu = new();
    private readonly ToolTip _layerControlToolTip = new() { InitialDelay = Theme.ToolTipHoverDelay, ReshowDelay = Theme.ToolTipHoverDelay, AutoPopDelay = 5000, ShowAlways = true };
    private string _layerControlToolTipText = "";
    private readonly ToolStripMenuItem _newDrawingLayerMenuItem;
    private readonly ToolStripMenuItem _copyFramesMenuItem;
    private readonly ToolStripMenuItem _pasteFramesMenuItem;
    private readonly ToolStripMenuItem _reverseFramesMenuItem;
    private readonly ToolStripMenuItem _insertFramesMenuItem;
    private readonly ToolStripMenuItem _deleteFramesMenuItem;
    private readonly ToolStripMenuItem _insertKeyframesMenuItem;
    private readonly ToolStripMenuItem _insertBlankKeyframesMenuItem;
    private readonly ToolStripMenuItem _convertToKeyframesMenuItem;
    private readonly ToolStripMenuItem _convertToBlankKeyframesMenuItem;
    private readonly ToolStripMenuItem _clearFramesMenuItem;
    private readonly ToolStripMenuItem _clearKeyframesMenuItem;
    private readonly ToolStripMenuItem _classicTweenMenuItem;
    private readonly ToolStripMenuItem _shapeTweenMenuItem;
    private readonly ToolStripMenuItem _removeTweenMenuItem;
    private readonly ToolStripMenuItem _newFolderLayerMenuItem;
    private readonly ToolStripMenuItem _newMaskLayerMenuItem;
    private readonly ToolStripMenuItem _toggleFolderMenuItem;
    private readonly ToolStripMenuItem _moveLayerOutOfMaskMenuItem;
    private readonly ToolStripMenuItem _moveLayerUpMenuItem;
    private readonly ToolStripMenuItem _moveLayerDownMenuItem;
    private readonly ToolStripMenuItem _removeLayersMenuItem;
    private readonly ToolStripMenuItem _renameLayerMenuItem;
    private readonly ToolStripMenuItem _layerColorMenuItem;
    private readonly ToolStripMenuItem _lockLayerMenuItem;
    private readonly ToolStripMenuItem _outlineLayerMenuItem;
    private readonly ToolStripMenuItem _showSelectedLayersMenuItem;
    private readonly ToolStripMenuItem _hideSelectedLayersMenuItem;
    private readonly Label _frameWidthLabel = CreateHeaderLabel("Frame width", "Timeline frame width");
    private readonly ModernSlider _frameWidthSlider = CreateFrameWidthSlider();
    private readonly ModernNumericUpDown _frameWidthInput = CreateFrameWidthInput();
    private readonly Label _frameHeightLabel = CreateHeaderLabel("Frame height", "Timeline frame height");
    private readonly ModernSlider _frameHeightSlider = CreateFrameHeightSlider();
    private readonly SvgToggleButton _playbackButton = CreateTimelineToggle(SvgIconKind.TimelinePlay, "Play animation", iconSize: 22);
    private readonly SvgToggleButton _loopPlaybackButton = CreateTimelineToggle(SvgIconKind.TimelineLoop, "Loop playback", iconSize: 22);
    private readonly SoloUnlockButton _soloUnlockButton = new()
    {
        Visible = false,
        TabStop = true
    };
    private readonly SvgToggleButton _autoKeyframeToggle = new(SvgIconKind.LinearAutoKeyframe, "Automatically insert a keyframe before canvas edits")
    {
        IconOnly = true,
        ShowCheckedBackground = true,
        IconSize = 22,
        AutoSize = false,
        AccessibleRole = AccessibleRole.CheckButton,
        AccessibleName = "Automatically insert a keyframe before canvas edits",
        Height = Theme.ControlHeightCompact
    };
    private readonly SvgToggleButton _onionSkinToggle = new(SvgIconKind.OnionSkin, "Enable onion skin for the drawing timeline")
    {
        IconOnly = true,
        ShowCheckedBackground = true,
        IconSize = 22,
        AutoSize = false,
        AccessibleRole = AccessibleRole.CheckButton,
        AccessibleName = "Enable onion skin for the drawing timeline",
        Height = Theme.ControlHeightCompact
    };
    private readonly SvgToggleButton _motionTrackToggle = new(SvgIconKind.MotionTrack, "Show the selected symbol's motion track on the Stage")
    {
        IconOnly = true,
        ShowCheckedBackground = true,
        IconSize = 22,
        AutoSize = false,
        AccessibleRole = AccessibleRole.CheckButton,
        AccessibleName = "Show the selected symbol's motion track on the Stage",
        Height = Theme.ControlHeightCompact
    };
    private readonly Label _onionPreviousLabel = CreateOnionSkinRangeLabel("Prev");
    private readonly ModernNumericUpDown _onionPreviousFrames = CreateOnionSkinRangeInput("Previous onion skin frames");
    private readonly Label _onionNextLabel = CreateOnionSkinRangeLabel("Next");
    private readonly ModernNumericUpDown _onionNextFrames = CreateOnionSkinRangeInput("Next onion skin frames");

    /// <summary>
    /// Upper bound for the shared range inputs while they hold absolute motion-track frames. The
    /// sampler clamps to the timeline duration, so this only has to be generous enough that the
    /// operator can type any frame the project could hold.
    /// </summary>
    private const int MaximumMotionTrackFrame = 100_000;
    private bool _updatingOnionSkinControls;
    private bool _updatingMotionTrackControls;

    /// <summary>Mode the shared range inputs were last rewording for; drives the republish on a switch.</summary>
    private bool _onionSkinRangeAbsoluteApplied;
    private bool _updatingFrameWidthControls;
    private bool _updatingFrameHeightControl;
    private bool _frameWidthCommitPending;
    private decimal _playbackFps = 30m;
    private HeaderLayoutKey? _headerLayoutKey;
    private (bool Enabled, bool Available, bool RangeVisible, int First, int Last)? _motionTrackPresentation;

    public event EventHandler? CurrentFrameChanged;
    internal event EventHandler? PlayheadScrubCompleted;
    internal bool IsScrubbingPlayhead => _draggingPlayhead || _audioRows.IsSeeking || _postTracks?.IsSeeking == true;
    public event EventHandler? ActiveLayerChanged;
    public event EventHandler? LayerVisibilityChanged;
    public event EventHandler? AddLayerRequested;
    public event EventHandler? AddFolderLayerRequested;
    public event EventHandler? AddMaskLayerRequested;
    public event EventHandler? MoveLayerOutOfMaskRequested;
    public event EventHandler? FrameWidthCommitted;
    public event EventHandler? FrameHeightCommitted;
    public event EventHandler? PlaybackRequested;
    public event EventHandler? LoopPlaybackRequested;
    public event EventHandler<(int Start, int End)>? LoopRangeRequested;

    private enum LoopRangeEdge { None, Start, End }
    private LoopRangeEdge _draggingLoopRangeEdge;
    private (int Start, int End) _loopRange;
    private (int Start, int End)? _loopRangePreview;

    public void SetLoopRange(int start, int end)
    {
        if (_loopRange == (start, end)) return;
        EndLoopRangeDrag(commit: false);
        _loopRange = (start, end);
        Invalidate(CreateLayout().RulerBounds);
    }
    private long _loopRangeGrabOffset;

    public bool LoopPlayback
    {
        get => _loopPlaybackButton.Checked;
        set
        {
            if (_loopPlaybackButton.Checked == value) return;
            _loopPlaybackButton.Checked = value;
            if (!value) EndLoopRangeDrag(commit: false);
            Invalidate(CreateLayout().RulerBounds);
        }
    }
    public event EventHandler? AutoKeyframeChanged;
    public event EventHandler? FrameSelectionChanged;
    public event EventHandler<TimelineFrameTransformRequestedEventArgs>? FrameTransformRequested;
    public event EventHandler? SelectedTweenChanged;
    public event EventHandler<TimelineCommandRequestedEventArgs>? CommandRequested;
    public event EventHandler<TimelineLayerMoveRequestedEventArgs>? LayerMoveRequested;
    public event EventHandler? RemoveLayersRequested;
    public event EventHandler? LayerRenameRequested;
    public event EventHandler? LayerColorRequested;
    public event EventHandler? LayerLockRequested;
    internal event Action<string, bool>? ShotSwitchRequested;
    public event EventHandler? LayerOutlineRequested;
    /// <summary>Raised when a chunk depth row toggles its own Z slice instead of a scene layer.</summary>
    internal event Action<int, bool>? ChunkDepthVisibilityRequested;
    /// <summary>Raised when a chunk depth row toggles the lock of its own Z slice.</summary>
    internal event Action<int>? ChunkDepthLockRequested;

    /// <summary>Unlock the selected layers and lock every other layer, mirroring solo visibility.</summary>
    public event EventHandler? SoloUnlockRequested;
    public event EventHandler? AllLayerVisibilityRequested;
    public event EventHandler? AllLayerLocksRequested;
    public event EventHandler? AllLayerOutlinesRequested;
    public event EventHandler? OnionSkinToggleRequested;
    public event EventHandler<TimelineOnionSkinRangeChangedEventArgs>? OnionSkinRangeChanged;
    public event EventHandler? OnionSkinRangeInteractionStarted;
    public event EventHandler? OnionSkinRangeInteractionCompleted;
    public event EventHandler? OnionSkinRangeInteractionCanceled;
    public event EventHandler? MotionTrackToggleRequested;
    public event EventHandler<TimelineMotionTrackRangeChangedEventArgs>? MotionTrackRangeChanged;

    /// <summary>
    /// True while the workbench is presenting a motion track for the selected symbol. Set by the
    /// workbench after it rebuilds the track, so the toggle reflects real availability.
    /// </summary>
    public bool MotionTrackToggleAvailable { get; set; }

    /// <summary>Checked state of the motion-track toggle, owned by the workbench.</summary>
    public bool MotionTrackEnabled { get; set; }

    /// <summary>
    /// First frame of the motion track's own sampling range. Unlike the onion-skin range this is an
    /// absolute frame, so moving the playhead never moves the sampled window.
    /// </summary>
    public int MotionTrackRangeFirst { get; set; }

    /// <summary>Last sampled frame of the motion track, inclusive.</summary>
    public int MotionTrackRangeLast { get; set; }

    /// <summary>True while the range inputs belong on the header, i.e. while a track is presented.</summary>
    public bool MotionTrackRangeVisible { get; set; }

    public TimelineStrip(VectorScene scene)
        : this((ITimelineContext)scene)
    {
    }

    public TimelineStrip(ITimelineContext context)
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.Opaque |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);
        BackColor = Theme.Top;
        ForeColor = Theme.Text;
        Font = Theme.UiFont(9);
        AccessibleName = "Timeline";
        MinimumSize = new Size(360, MinimumExpandedHeightFor(96));
        TabStop = true;
        _copyFramesMenuItem = CreateContextMenuItem("Copy Frames", TimelineCommand.CopyFrames, Keys.Control | Keys.C);
        _pasteFramesMenuItem = CreateContextMenuItem("Paste Frames", TimelineCommand.PasteFrames, Keys.Control | Keys.V);
        _reverseFramesMenuItem = CreateContextMenuItem("Reverse Frames", TimelineCommand.ReverseFrames, Keys.None);
        _insertFramesMenuItem = CreateContextMenuItem("Insert Frames", TimelineCommand.InsertFrames, Keys.F5);
        _deleteFramesMenuItem = CreateContextMenuItem("Delete Frames", TimelineCommand.DeleteFrames, Keys.Shift | Keys.F5);
        _insertKeyframesMenuItem = CreateContextMenuItem("Insert Keyframes", TimelineCommand.InsertKeyframes, Keys.F6);
        _insertBlankKeyframesMenuItem = CreateContextMenuItem("Insert Blank Keyframes", TimelineCommand.InsertBlankKeyframes, Keys.F7);
        _convertToKeyframesMenuItem = CreateContextMenuItem("Convert to Keyframes", TimelineCommand.ConvertToKeyframes, Keys.None);
        _convertToBlankKeyframesMenuItem = CreateContextMenuItem("Convert to Blank Keyframes", TimelineCommand.ConvertToBlankKeyframes, Keys.None);
        _clearFramesMenuItem = CreateContextMenuItem("Clear Frames", TimelineCommand.ClearFrames, Keys.None);
        _clearKeyframesMenuItem = CreateContextMenuItem("Clear Keyframes", TimelineCommand.ClearKeyframes, Keys.Shift | Keys.F6);
        _classicTweenMenuItem = CreateContextMenuItem("Create Classic Tween", TimelineCommand.ClassicTween, Keys.None);
        _shapeTweenMenuItem = CreateContextMenuItem("Create Shape Tween", TimelineCommand.ShapeTween, Keys.None);
        _removeTweenMenuItem = CreateContextMenuItem("Remove Tween", TimelineCommand.RemoveTween, Keys.None);
        _newDrawingLayerMenuItem = new ToolStripMenuItem("New Drawing Layer", null, (_, _) => AddLayerRequested?.Invoke(this, EventArgs.Empty));
        _newFolderLayerMenuItem = new ToolStripMenuItem("New Folder Layer", null, (_, _) => AddFolderLayerRequested?.Invoke(this, EventArgs.Empty));
        _newMaskLayerMenuItem = new ToolStripMenuItem("New Mask Layer", null, (_, _) => AddMaskLayerRequested?.Invoke(this, EventArgs.Empty));
        _toggleFolderMenuItem = new ToolStripMenuItem("Collapse Folder", null, (_, _) => ToggleActiveTrackGroupCollapsed());
        _moveLayerOutOfMaskMenuItem = new ToolStripMenuItem("Move Out of Mask Layer", null, (_, _) => MoveLayerOutOfMaskRequested?.Invoke(this, EventArgs.Empty));
        _moveLayerUpMenuItem = new ToolStripMenuItem("Move Layer Up", null, (_, _) => RequestLayerMove(-1));
        _moveLayerDownMenuItem = new ToolStripMenuItem("Move Layer Down", null, (_, _) => RequestLayerMove(1));
        _removeLayersMenuItem = new ToolStripMenuItem("Delete Layer", null, (_, _) => RemoveLayersRequested?.Invoke(this, EventArgs.Empty));
        _renameLayerMenuItem = new ToolStripMenuItem("Rename Layer", null, (_, _) => LayerRenameRequested?.Invoke(this, EventArgs.Empty))
        {
            ShortcutKeys = Keys.Shift | Keys.F2
        };
        _layerColorMenuItem = new ToolStripMenuItem("Layer Color", null, (_, _) => LayerColorRequested?.Invoke(this, EventArgs.Empty));
        _lockLayerMenuItem = new ToolStripMenuItem("Lock Layer", null, (_, _) => LayerLockRequested?.Invoke(this, EventArgs.Empty));
        _outlineLayerMenuItem = new ToolStripMenuItem("Show Layer as Outline", null, (_, _) => LayerOutlineRequested?.Invoke(this, EventArgs.Empty));
        _showSelectedLayersMenuItem = new ToolStripMenuItem("Show Selected Layers", null, (_, _) => SetSelectedTrackVisibility(true));
        _hideSelectedLayersMenuItem = new ToolStripMenuItem("Hide Selected Layers", null, (_, _) => SetSelectedTrackVisibility(false));
        _layerContextMenu.Items.AddRange(new ToolStripItem[]
        {
            _newDrawingLayerMenuItem,
            _newFolderLayerMenuItem,
            _newMaskLayerMenuItem,
            _toggleFolderMenuItem,
            _moveLayerOutOfMaskMenuItem,
            new ToolStripSeparator(),
            _moveLayerUpMenuItem,
            _moveLayerDownMenuItem,
            new ToolStripSeparator(),
            _removeLayersMenuItem,
            new ToolStripSeparator(),
            _showSelectedLayersMenuItem,
            _hideSelectedLayersMenuItem,
            new ToolStripSeparator(),
            _renameLayerMenuItem,
            _lockLayerMenuItem,
            _outlineLayerMenuItem,
            _layerColorMenuItem
        });
        _frameContextMenu.Items.AddRange(new ToolStripItem[]
        {
            _copyFramesMenuItem,
            _pasteFramesMenuItem,
            _reverseFramesMenuItem,
            new ToolStripSeparator(),
            _insertFramesMenuItem,
            _deleteFramesMenuItem,
            _insertKeyframesMenuItem,
            _insertBlankKeyframesMenuItem,
            new ToolStripSeparator(),
            _convertToKeyframesMenuItem,
            _convertToBlankKeyframesMenuItem,
            _clearFramesMenuItem,
            _clearKeyframesMenuItem,
            new ToolStripSeparator(),
            _classicTweenMenuItem,
            _shapeTweenMenuItem,
            new ToolStripSeparator(),
            _removeTweenMenuItem
        });
        _layerContextMenu.Opening += HandleLayerContextMenuOpening;
        _frameContextMenu.Opening += HandleFrameContextMenuOpening;
        _frameSelectionAutoScrollTimer.Tick += (_, _) => TickFrameSelectionAutoScroll();
        _frameWidthCommitTimer.Tick += (_, _) => CommitFrameWidthChange();
        _commandFeedbackTimer.Tick += (_, _) => TickCommandFeedback();
        _layerFeedbackTimer.Tick += (_, _) => TickLayerFeedback();
        _layerDragScrollTimer.Tick += (_, _) => TickLayerDragScroll();
        _editingHighlightTimer.Tick += (_, _) => TickEditingHighlight();
        _autoKeyframeToggle.CheckedChanged += (_, _) => AutoKeyframeChanged?.Invoke(this, EventArgs.Empty);
        _onionSkinToggle.CheckedChanged += (_, _) =>
        {
            if (!_updatingOnionSkinControls) OnionSkinToggleRequested?.Invoke(this, EventArgs.Empty);
        };
        _motionTrackToggle.CheckedChanged += (_, _) =>
        {
            if (!_updatingMotionTrackControls) MotionTrackToggleRequested?.Invoke(this, EventArgs.Empty);
        };
        _onionPreviousFrames.ValueChanged += (_, _) => RaiseOnionSkinRangeChanged();
        _onionNextFrames.ValueChanged += (_, _) => RaiseOnionSkinRangeChanged();
        _onionPreviousFrames.InteractionStarted += (_, _) => RaiseOnionSkinRangeInteraction(OnionSkinRangeInteractionStarted);
        _onionNextFrames.InteractionStarted += (_, _) => RaiseOnionSkinRangeInteraction(OnionSkinRangeInteractionStarted);
        _onionPreviousFrames.InteractionCompleted += (_, _) => RaiseOnionSkinRangeInteraction(OnionSkinRangeInteractionCompleted);
        _onionNextFrames.InteractionCompleted += (_, _) => RaiseOnionSkinRangeInteraction(OnionSkinRangeInteractionCompleted);
        _onionPreviousFrames.InteractionCanceled += (_, _) => RaiseOnionSkinRangeInteraction(OnionSkinRangeInteractionCanceled);
        _onionNextFrames.InteractionCanceled += (_, _) => RaiseOnionSkinRangeInteraction(OnionSkinRangeInteractionCanceled);
        _frameWidthSlider.ValueChanged += (_, _) =>
        {
            if (_updatingFrameWidthControls) return;
            SetFrameCellWidth(_frameWidthSlider.Value);
            ScheduleFrameWidthCommit();
        };
        _frameWidthInput.ValueChanged += (_, _) =>
        {
            if (_updatingFrameWidthControls) return;
            SetFrameCellWidth((int)_frameWidthInput.Value);
            ScheduleFrameWidthCommit();
        };
        _frameWidthSlider.InteractionCompleted += (_, _) => CommitFrameWidthChange();
        _frameWidthInput.InteractionCompleted += (_, _) => CommitFrameWidthChange();
        _frameWidthLabel.TextChanged += (_, _) => RefreshHeaderLayoutAfterTextChange();
        _frameHeightLabel.TextChanged += (_, _) => RefreshHeaderLayoutAfterTextChange();
        _autoKeyframeToggle.TextChanged += (_, _) => RefreshHeaderLayoutAfterTextChange();
        _frameHeightSlider.ValueChanged += (_, _) =>
        {
            if (!_updatingFrameHeightControl) FrameHeightPreset = (TimelineFrameHeightPreset)_frameHeightSlider.Value;
        };
        _frameHeightSlider.InteractionCompleted += (_, _) => FrameHeightCommitted?.Invoke(this, EventArgs.Empty);
        _motionParentToggle.Click += (_, _) => MotionParentingVisible = _motionParentToggle.Checked;
        _playbackButton.AutoCheck = false;
        _playbackButton.Click += (_, _) => PlaybackRequested?.Invoke(this, EventArgs.Empty);
        _loopPlaybackButton.AutoCheck = false;
        _loopPlaybackButton.Click += (_, _) => LoopPlaybackRequested?.Invoke(this, EventArgs.Empty);
        _soloUnlockButton.Click += (_, _) => SoloUnlockSelectedTracks();
        Controls.AddRange([
            _frameWidthLabel,
            _frameWidthSlider,
            _frameWidthInput,
            _frameHeightLabel,
            _frameHeightSlider,
            _motionParentToggle,
            _playbackButton,
            _loopPlaybackButton,
            _soloUnlockButton,
            _autoKeyframeToggle,
            _onionSkinToggle,
            _motionTrackToggle,
            _onionPreviousLabel,
            _onionPreviousFrames,
            _onionNextLabel,
            _onionNextFrames
        ]);
        InitializeTabGroupUi();
        InitializeAudioUi();
        BindContext(context);
    }

    private void RefreshHeaderLayoutAfterTextChange()
    {
        _headerLayoutKey = null;
        if (_timeline is null) return;
        LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
        Invalidate();
    }

    public ITimelineContext Context => _context;
    internal AnimationTimeline BoundTimeline => _timeline;

    public bool AutoKeyframeEnabled
    {
        get => _autoKeyframeToggle.Checked;
        set
        {
            if (_autoKeyframeToggle.Checked != value) _autoKeyframeToggle.Checked = value;
        }
    }

    public decimal PlaybackFps
    {
        get => _playbackFps;
        set
        {
            var next = Math.Clamp(value, 1m, 120m);
            if (_playbackFps == next) return;
            _playbackFps = next;
            BindPostTracks();
            SyncAudioWindow(CreateLayout());
            UpdateAudioCommands();
            SetFirstVisibleFrame(_firstVisibleFrame, invalidate: false);
            Invalidate();
        }
    }

    public int FrameWidth
    {
        get => _frameCellWidth;
        set => SetFrameCellWidth(value);
    }

    internal bool SimpleSelectionHighlightEnabled
    {
        get => _simpleSelectionHighlightEnabled;
        set
        {
            if (_simpleSelectionHighlightEnabled == value) return;
            _simpleSelectionHighlightEnabled = value;
            UpdateEditingHighlightAnimation();
            Invalidate();
        }
    }

    public TimelineFrameHeightPreset FrameHeightPreset
    {
        get => _frameHeightPreset;
        set => SetFrameHeightPreset(value);
    }

    public int FrameHeight => _rowHeight;

    internal void SetExposureAppearance(TimelineExposureColorMode mode, Color customColor, bool showOutline)
    {
        if (_exposureColorMode == mode && _customExposureColor == customColor && _showExposureOutline == showOutline) return;
        _exposureColorMode = mode;
        _customExposureColor = customColor;
        _showExposureOutline = showOutline;
        Invalidate();
    }

    private void SetFrameHeightPreset(TimelineFrameHeightPreset value)
    {
        var next = Enum.IsDefined(value) ? value : TimelineFrameHeightPreset.Medium;
        _updatingFrameHeightControl = true;
        try
        {
            var index = (int)next;
            if (_frameHeightSlider.Value != index) _frameHeightSlider.Value = index;
        }
        finally
        {
            _updatingFrameHeightControl = false;
        }

        if (_frameHeightPreset == next) return;
        var previousLayout = CreateLayout();
        var activeTrackPosition = VisibleTrackPosition(GetActiveTrackIndex());
        var activeTrackCenter = activeTrackPosition < 0
            ? previousLayout.RowTop + _rowHeight * 0.5f
            : previousLayout.RowTop
                + (activeTrackPosition - _firstVisibleTrack) * _rowHeight
                + _rowHeight * 0.5f;
        _frameHeightPreset = next;
        _rowHeight = ScaleTimelineMetric(RowHeightFor(next));
        var nextLayout = CreateLayout();
        LayoutHeaderControls(nextLayout, IsOnionSkinControlsAvailable());
        if (activeTrackPosition >= 0)
        {
            var desiredRow = (int)MathF.Round(
                (activeTrackCenter - nextLayout.RowTop - _rowHeight * 0.5f) / _rowHeight);
            SetFirstVisibleTrack(activeTrackPosition - desiredRow, invalidate: false);
        }
        EnsureActiveTrackVisible();
        Invalidate();
    }

    internal static int RowHeightFor(TimelineFrameHeightPreset preset)
    {
        return preset switch
        {
            TimelineFrameHeightPreset.Low => LowRowHeight,
            TimelineFrameHeightPreset.High => HighRowHeight,
            _ => RowHeight
        };
    }

    internal static int MinimumExpandedHeightFor(int dpi) =>
        ScaleTimelineMetric(ToolbarHeaderLogicalHeight, dpi) + ScaleTimelineMetric(TabGroupRowLogicalHeight, dpi)
        + 2 * ScaleTimelineMetric(RulerBandLogicalHeight, dpi) + ScaleTimelineMetric(HighRowHeight, dpi) + HorizontalScrollHeight;

    private void SetFrameCellWidth(int value)
    {
        var next = Math.Clamp(value, MinimumFrameCellWidth, MaximumFrameCellWidth);
        _updatingFrameWidthControls = true;
        try
        {
            if (_frameWidthSlider.Value != next) _frameWidthSlider.Value = next;
            if ((int)_frameWidthInput.Value != next) _frameWidthInput.Value = next;
        }
        finally
        {
            _updatingFrameWidthControls = false;
        }

        if (_frameCellWidth == next) return;
        var previousLayout = CreateLayout();
        var playheadCenter = previousLayout.TrackLeft
            + (_currentFrame - _firstVisibleFrame) * _frameCellWidth
            + _frameCellWidth * 0.5f;
        _frameCellWidth = next;
        LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
        var nextLayout = CreateLayout();
        var playheadColumn = (int)MathF.Round(
            (playheadCenter - nextLayout.TrackLeft - _frameCellWidth * 0.5f) / _frameCellWidth);
        SetFirstVisibleFrame(_currentFrame - playheadColumn, invalidate: false);
        EnsureCurrentFrameVisibleCore();
        Invalidate();
    }

    private void ScheduleFrameWidthCommit()
    {
        _frameWidthCommitPending = true;
        _frameWidthCommitTimer.Stop();
        _frameWidthCommitTimer.Start();
    }

    private void CommitFrameWidthChange()
    {
        _frameWidthCommitTimer.Stop();
        if (!_frameWidthCommitPending) return;
        _frameWidthCommitPending = false;
        FrameWidthCommitted?.Invoke(this, EventArgs.Empty);
    }

    public string? ActiveTrackId
    {
        get
        {
            var index = GetActiveTrackIndex();
            return index >= 0 && index < TrackCount ? _timeline.Tracks[index].Id : null;
        }
    }

    public int ActiveTrackIndex
    {
        get => GetActiveTrackIndex();
        set => SetActiveTrack(value);
    }

    public IReadOnlyList<TimelineFrameCell> SelectedFrameCells => SelectedCells();

    public bool HasFrameSelection => _selectedFrameCells.Count > 0;

    public TimelineTweenSelection? SelectedTween => ResolveLiveTweenSelection(_selectedTween);

    internal TimelineSelectionSnapshot CaptureSelectionSnapshot()
    {
        return new TimelineSelectionSnapshot(
            _selectedFrameCells.ToArray(),
            _selectionAnchor,
            _activeTrackId,
            _selectedLayerTrackIds.ToArray(),
            _layerSelectionAnchorTrackId);
    }

    internal void RestoreSelectionSnapshot(TimelineSelectionSnapshot snapshot)
    {
        var activeTrack = TrackIndexForId(snapshot.ActiveTrackId ?? "");
        if (IsTrackEditableInCurrentPresentation(activeTrack)) SetActiveTrack(activeTrack);

        _selectedLayerTrackIds.Clear();
        foreach (var trackId in snapshot.SelectedLayerTrackIds)
        {
            var trackIndex = TrackIndexForId(trackId);
            if (IsTrackEditableInCurrentPresentation(trackIndex) && IsTrackSelectableRow(trackIndex))
            {
                _selectedLayerTrackIds.Add(trackId);
            }
        }
        _layerSelectionAnchorTrackId = snapshot.LayerAnchorTrackId is { } layerAnchor
            && _selectedLayerTrackIds.Contains(layerAnchor)
                ? layerAnchor
                : null;

        var cells = snapshot.FrameCells
            .Where(cell => IsTrackEditableInCurrentPresentation(TrackIndexForId(cell.TrackId))
                && cell.Frame >= StartFrame)
            .ToArray();
        var anchor = snapshot.FrameAnchor is { } frameAnchor
            && IsTrackEditableInCurrentPresentation(TrackIndexForId(frameAnchor.TrackId))
            && frameAnchor.Frame >= StartFrame
                ? frameAnchor
                : (TimelineFrameCell?)null;
        SetFrameSelection(cells, anchor);
        EnsureActiveTrackVisible();
        EnsureCurrentFrameVisible();
    }

    public IReadOnlyList<string> SelectedLayerTargetIds => SelectedLayerTrackIndices()
        .Select(trackIndex => _timeline.Tracks[trackIndex].TargetId)
        .ToArray();

    internal IReadOnlyList<string> SelectedRemovableLayerTargetIds => VisibleTrackIndices()
        .Where(trackIndex => IsTrackSelected(trackIndex)
            && IsTrackEditableInCurrentPresentation(trackIndex)
            && (IsTrackLayer(trackIndex) || IsSceneShotTrack(trackIndex)))
        .Select(trackIndex => _timeline.Tracks[trackIndex].TargetId)
        .ToArray();

    public int SelectedLayerCount => SelectedLayerTrackIndices().Count;

    public int CurrentFrame
    {
        get => _currentFrame;
        set
        {
            var next = Math.Clamp(value, StartFrame, EndFrame);
            if (_currentFrame == next)
            {
                if (EnsureCurrentFrameVisibleCore()) InvalidateFrameViewport();
                return;
            }

            var previousFrame = _currentFrame;
            _currentFrame = next;
            UpdatePostCursor();
            var layout = CreateLayout();
            if (EnsureCurrentFrameVisibleCore(layout))
            {
                // This scroll changes only the playhead and the first visible
                // frame. Both are part of the retained timeline image key.
                _invalidatingPlayhead = true;
                try
                {
                    InvalidateFrameViewport();
                    InvalidateCursorTimeTransition(layout, previousFrame, next);
                }
                finally { _invalidatingPlayhead = false; }
            }
            else InvalidateFrameTransition(layout, previousFrame, next);
            if (_showAudio)
            {
                SyncAudioWindow(CreateLayout());
                UpdateAudioCommands();
            }
            if (_draggingFrameSelection) _frameSelectionFramePending = true;
            else CurrentFrameChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void PresentPlaybackFrame()
    {
        if (!Visible || !IsHandleCreated) return;
        // CurrentFrame has already invalidated the old and new playheads.
        // The waveform is a child window with its own paint queue.
        Update();
        if (_audioRows.Visible) _audioRows.Update();
    }

    public string FrameStatusText
    {
        get => FormatFrameStatus(CurrentFrame.ToString());
    }

    internal string FrameStatusSizingText => FormatFrameStatus(
        new string('8', Math.Max(0, _knownFrameCount - 1).ToString().Length));

    private string FormatFrameStatus(string frame)
    {
        var contextName = _sceneDefinition?.Name ?? _drawingObjectDefinition?.Name ?? UiLocalization.T("Drawing Timeline");
        var name = ResolveTimelineHeaderLabel(contextName);
        var last = _postMode ? EndFrame : Math.Max(0, _knownFrameCount - 1);
        return $"{name}    {UiLocalization.T("Frame")} {frame} / {last}";
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (_isPlaying == value) return;
            _isPlaying = value;
            UpdatePostCommands();
            _playbackButton.Icon = value ? SvgIconKind.TimelinePause : SvgIconKind.TimelinePlay;
            _playbackButton.Checked = value;
            UpdatePlaybackToolTips();
            _playbackButton.Invalidate();
            Invalidate();
        }
    }

    public int StartFrame
    {
        get => _postMode ? 0 : _startFrame;
        set
        {
            var next = Math.Clamp(value, 0, Math.Max(0, FrameCount - 1));
            if (next > _endFrame) _endFrame = next;
            if (_startFrame == next) return;
            _startFrame = next;
            ResetFrameSelectionGeometry();
            CurrentFrame = _currentFrame;
            EnsureCurrentFrameVisible();
            Invalidate();
        }
    }

    public int EndFrame
    {
        get => _postMode && _sceneDefinition != null ? _sceneDefinition.PostDuration(PlaybackFps) - 1 : _endFrame;
        set
        {
            var next = Math.Clamp(value, 0, Math.Max(0, FrameCount - 1));
            if (next < _startFrame)
            {
                _startFrame = next;
                ResetFrameSelectionGeometry();
            }
            if (_endFrame == next) return;
            _endFrame = next;
            CurrentFrame = _currentFrame;
            EnsureCurrentFrameVisible();
            Invalidate();
        }
    }

    private int FrameCount => Math.Max(1, Math.Max(_context.FrameCount, _timeline.Duration));
    private int TrackCount => _timeline.Tracks.Count;

    public void BindScene(VectorScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        BindContext(scene);
    }

    public void BindSceneDefinition(SceneDefinition scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        BindContext(scene);
    }

    public void BindContext(ITimelineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_draggedLayerTrackId is not null || _draggingFrameTransform) EndMouseDrag(canceled: true);
        EndLoopRangeDrag(commit: false);
        CancelMotionParentingDrag();
        CancelTabGroupDrag();
        var hadSelectedTween = _selectedTween is not null;
        CancelCommandFeedback();
        CancelLayerFeedback();

        if (_timeline is not null)
        {
            _timeline.Changed -= HandleTimelineChanged;
            _timeline.TabGroupsChanged -= HandleTabGroupsChanged;
        }

        var contextChanged = !ReferenceEquals(_context, context);
        if (contextChanged) _soloVisibilityRequested = false;
        ClearMotionParentHover();
        _context = context;
        _vectorScene = context as VectorScene;
        _drawingObjectDefinition = context as DrawingObjectDefinition;
        _sceneDefinition = context as SceneDefinition;
        _context.SynchronizeTimelineTracks();
        _timeline = _context.Timeline;
        _presentedTabGroupId = _timeline.ActiveTabGroupId;
        _timeline.Changed += HandleTimelineChanged;
        _timeline.TabGroupsChanged += HandleTabGroupsChanged;

        _knownFrameCount = FrameCount;
        _startFrame = 0;
        _endFrame = Math.Max(0, _knownFrameCount - 1);
        _currentFrame = Math.Clamp(_currentFrame, StartFrame, EndFrame);
        _firstVisibleFrame = _startFrame;
        _firstVisibleTrack = 0;
        BindAudio(contextChanged);
        _wheelRemainder = 0;
        _collapsedFolderLayerIds.Clear();
        _collapsedMaskLayerIds.Clear();
        _collapsedTabGroupTrackIds.Clear();
        if (_sceneDefinition?.BlockGrid is { SectionDepth: 0 }
            && _timeline.TabGroups.FirstOrDefault(group => group.Name == SceneBlockChunk.SceneLayerGroupName) is { } terrain
            && _timeline.Tracks.FirstOrDefault(track => track.TabGroupId == terrain.Id) is { } firstDepthTrack)
            _collapsedTabGroupTrackIds.Add(terrain.Id, firstDepthTrack.Id);
        InvalidateTimelineStructureCache();
        _activeTrackId = TrackCount > 0 ? _timeline.Tracks[Math.Max(0, GetModelActiveTrackIndex())].Id : null;
        _selectedFrameCells.Clear();
        _selectedTween = null;
        _selectedLayerTrackIds.Clear();
        _selectionAnchor = null;
        _layerSelectionAnchorTrackId = _activeTrackId;
        if (!string.IsNullOrWhiteSpace(_activeTrackId)) _selectedLayerTrackIds.Add(_activeTrackId);
        _knownLayerVisuals = CaptureLayerVisualSnapshots();
        CaptureKnownTrackStructure();
        RefreshOnionSkinControls();
        EnsureActiveTrackVisible();
        EnsureCurrentFrameVisible();
        Invalidate();
        if (hadSelectedTween) SelectedTweenChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshTimeline()
    {
        BindAudio(contextChanged: false);
        _context.SynchronizeTimelineTracks();
        var boundTimeline = _context.Timeline;
        if (!ReferenceEquals(_timeline, boundTimeline))
        {
            _timeline.Changed -= HandleTimelineChanged;
            _timeline.TabGroupsChanged -= HandleTabGroupsChanged;
            _timeline = boundTimeline;
            _timeline.Changed += HandleTimelineChanged;
            _timeline.TabGroupsChanged += HandleTabGroupsChanged;
        }

        InvalidateTimelineStructureCache();
        PruneCollapsedLayerGroupIds();
        PruneLayerSelection();
        DetectLayerCollectionFeedback();
        CaptureKnownTrackStructure();
        UpdateFrameBoundsForTimelineChange();
        RefreshOnionSkinControls();
        EnsureActiveTrackVisible();
        EnsureCurrentFrameVisible();
        UpdateSelectedTweenFromFrameSelection(forceNotification: _selectedTween is not null);
        Invalidate();
    }

    public void SelectModelActiveTrack(bool clearFrameSelection = false)
    {
        var trackIndex = GetModelActiveTrackIndex();
        if (trackIndex < 0) return;
        _selectedLayerTrackIds.Clear();
        if (IsTrackSelectableRow(trackIndex)) _selectedLayerTrackIds.Add(_timeline.Tracks[trackIndex].Id);
        _layerSelectionAnchorTrackId = _timeline.Tracks[trackIndex].Id;
        SetActiveTrack(trackIndex);
        if (clearFrameSelection) ClearSelectionFromEmptyArea();
    }

    internal bool SelectSingleLayerTarget(string targetId, bool notifyActiveLayerChanged = true)
    {
        if (string.IsNullOrWhiteSpace(targetId)) return false;
        for (var trackIndex = 0; trackIndex < TrackCount; trackIndex++)
        {
            if (!IsTrackSelectableRow(trackIndex)
                || !IsTrackEditableInCurrentPresentation(trackIndex)
                || !string.Equals(_timeline.Tracks[trackIndex].TargetId, targetId, StringComparison.Ordinal))
            {
                continue;
            }

            if (!IsTrackInActiveTabGroup(trackIndex))
            {
                _timeline.SetActiveTabGroup(_timeline.Tracks[trackIndex].TabGroupId);
            }

            var previousSuppress = _suppressActiveLayerChanged;
            _suppressActiveLayerChanged = previousSuppress || !notifyActiveLayerChanged;
            try
            {
                SelectLayerTrack(trackIndex, Keys.None);
            }
            finally
            {
                _suppressActiveLayerChanged = previousSuppress;
            }
            return true;
        }

        return false;
    }

    public void SelectSingleFrame(string trackId, int frame)
    {
        var trackIndex = TrackIndexForId(trackId);
        if (!IsTrackEditableInCurrentPresentation(trackIndex)) return;
        SelectLayerTrack(trackIndex, Keys.None);
        var next = Math.Max(frame, StartFrame);
        var cell = new TimelineFrameCell(trackId, next);
        SetFrameSelection([cell], cell);
        CurrentFrame = next;
    }

    internal void SelectFrameCells(
        IEnumerable<TimelineFrameCell> cells,
        TimelineFrameCell? anchor = null)
    {
        var validCells = cells
            .Where(cell => IsTrackEditableInCurrentPresentation(TrackIndexForId(cell.TrackId))
                && cell.Frame >= StartFrame)
            .Distinct()
            .ToArray();
        if (validCells.Length == 0) return;

        var activeTrack = TrackIndexForId(validCells[0].TrackId);
        if (activeTrack >= 0) SelectLayerTrack(activeTrack, Keys.None);
        SetFrameSelection(validCells, anchor ?? validCells[0]);
    }

    internal void ClearSelectionFromEmptyArea(bool notifyStage = false)
    {
        var frameSelectionChanged = _selectedFrameCells.Count > 0 || _selectionAnchor is not null;
        _selectedFrameCells.Clear();
        _selectionAnchor = null;

        var activeTrack = GetActiveTrackIndex();
        var layerSelectionChanged = _selectedLayerTrackIds.Count > 1;
        if (layerSelectionChanged)
        {
            _selectedLayerTrackIds.Clear();
            if (IsTrackSelectableRow(activeTrack))
            {
                var trackId = _timeline.Tracks[activeTrack].Id;
                _selectedLayerTrackIds.Add(trackId);
                _layerSelectionAnchorTrackId = trackId;
            }
            else
            {
                _layerSelectionAnchorTrackId = null;
            }
        }

        if (frameSelectionChanged || notifyStage) NotifyFrameSelectionChanged(frameSelectionChanged || layerSelectionChanged);
        else if (layerSelectionChanged) Invalidate();
    }

    public void RefreshOnionSkinControls()
    {
        _layerControlToolTip.SetToolTip(_onionSkinToggle, UiLocalization.T("Enable onion skin for the drawing timeline"));
        var drawingScene = DrawingScene();
        var sceneDefinition = drawingScene is null ? _sceneDefinition : null;
        var available = !_shotFilterActive && (drawingScene is not null || sceneDefinition is not null);
        var enabled = drawingScene?.OnionSkinEnabled ?? sceneDefinition?.OnionSkinEnabled == true;
        var previousFrames = drawingScene?.OnionSkinPreviousFrames ?? sceneDefinition?.OnionSkinPreviousFrames ?? 0;
        var nextFrames = drawingScene?.OnionSkinNextFrames ?? sceneDefinition?.OnionSkinNextFrames ?? 0;

        _updatingOnionSkinControls = true;
        try
        {
            if (_onionSkinToggle.Enabled != available) _onionSkinToggle.Enabled = available;
            if (_onionSkinToggle.Checked != enabled) _onionSkinToggle.Checked = enabled;
            ApplyOnionSkinRangeControlMode();
            if (available)
            {
                // Same two inputs, two meanings: with a track presented they carry its absolute
                // window, otherwise the onion skin's relative counts.
                var firstValue = MotionTrackRangeVisible ? MotionTrackRangeFirst : previousFrames;
                var lastValue = MotionTrackRangeVisible ? MotionTrackRangeLast : nextFrames;
                if (_onionPreviousFrames.Value != firstValue) _onionPreviousFrames.Value = firstValue;
                if (_onionNextFrames.Value != lastValue) _onionNextFrames.Value = lastValue;
            }
        }
        finally
        {
            _updatingOnionSkinControls = false;
        }

        if (!enabled) ResetOnionSkinRangeHandleInteraction();
        LayoutHeaderControls(CreateLayout(), available);
    }

    /// <summary>
    /// Rewords the shared range inputs for the mode they are in. The controls themselves are never
    /// swapped: onion skin reads them as "frames before/after the playhead" and the motion track reads
    /// them as "first/last frame", so only the wording and the upper bound follow the mode.
    /// </summary>
    private void ApplyOnionSkinRangeControlMode()
    {
        var absolute = MotionTrackRangeVisible;
        _onionSkinRangeAbsoluteApplied = absolute;
        var maximum = absolute ? MaximumMotionTrackFrame : VectorScene.MaximumOnionSkinFrames;
        if (_onionPreviousFrames.Maximum != maximum) _onionPreviousFrames.Maximum = maximum;
        if (_onionNextFrames.Maximum != maximum) _onionNextFrames.Maximum = maximum;

        ApplyRangeLabel(
            _onionPreviousLabel,
            absolute,
            relativeText: "Prev",
            absoluteText: "Start",
            relativeAccessibleName: "Previous onion skin frames",
            absoluteAccessibleName: "Motion track first frame");
        ApplyRangeLabel(
            _onionNextLabel,
            absolute,
            relativeText: "Next",
            absoluteText: "End",
            relativeAccessibleName: "Next onion skin frames",
            absoluteAccessibleName: "Motion track last frame");
    }

    private static void ApplyRangeLabel(
        Label label,
        bool absolute,
        string relativeText,
        string absoluteText,
        string relativeAccessibleName,
        string absoluteAccessibleName)
    {
        var text = absolute ? absoluteText : relativeText;
        var accessibleName = absolute ? absoluteAccessibleName : relativeAccessibleName;
        var localizedText = UiLocalization.T(text);
        if (!string.Equals(label.Text, localizedText, StringComparison.Ordinal)) label.Text = localizedText;
        var color = absolute ? Theme.AccentLabel : Theme.SecondaryText;
        if (label.ForeColor != color) label.ForeColor = color;
        if (!string.Equals(label.AccessibleName, accessibleName, StringComparison.Ordinal))
        {
            label.AccessibleName = accessibleName;
        }
    }

    /// <summary>
    /// Mirrors the motion-track toggle against the editing state. Availability and the checked
    /// value are owned by the workbench, because the track only exists while a symbol instance is
    /// selected; the strip never infers that from the timeline context alone.
    /// </summary>
    public void RefreshMotionTrackControls()
    {
        var presentation = (MotionTrackEnabled, MotionTrackToggleAvailable, MotionTrackRangeVisible,
            MotionTrackRangeVisible ? MotionTrackRangeFirst : 0,
            MotionTrackRangeVisible ? MotionTrackRangeLast : 0);
        var motionHint = UiLocalization.T(MotionTrackToggleAvailable
            ? "Show the selected symbol's motion track on the Stage"
            : "Place a symbol instance from the Vault in the current workspace to enable motion track.");
        if (_motionTrackToggle.AccessibleDescription != motionHint)
        {
            _motionTrackToggle.AccessibleDescription = motionHint;
            _layerControlToolTip.SetToolTip(_motionTrackToggle, motionHint);
        }
        _updatingMotionTrackControls = true;
        try
        {
            if (_motionTrackToggle.Checked != MotionTrackEnabled) _motionTrackToggle.Checked = MotionTrackEnabled;
            if (_motionTrackToggle.Enabled != MotionTrackToggleAvailable)
            {
                _motionTrackToggle.Enabled = MotionTrackToggleAvailable;
            }

        }
        finally
        {
            _updatingMotionTrackControls = false;
        }

        // The two range inputs are shared, so a mode switch or a new window has to republish them;
        // otherwise they would keep showing the onion-skin counts the operator just left behind.
        if (MotionTrackRangeVisible || _onionSkinRangeAbsoluteApplied) RefreshOnionSkinControls();

        if (_motionTrackPresentation != presentation)
        {
            LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
            _motionTrackPresentation = presentation;
            Invalidate();
        }
    }

    private void ResetOnionSkinRangeHandleInteraction()
    {
        var wasDragging = _draggingOnionSkinRangeHandle != TimelineOnionSkinRangeHandle.None;
        var wasHovered = _hoveredOnionSkinRangeHandle != TimelineOnionSkinRangeHandle.None;
        if (!wasDragging && !wasHovered) return;

        _draggingOnionSkinRangeHandle = TimelineOnionSkinRangeHandle.None;
        _hoveredOnionSkinRangeHandle = TimelineOnionSkinRangeHandle.None;
        Cursor = BlackArrowCursor;
        if (wasDragging)
        {
            OnionSkinRangeInteractionCanceled?.Invoke(this, EventArgs.Empty);
            if (Capture) Capture = false;
        }
        Invalidate();
    }

    public void EnsureCurrentFrameVisible()
    {
        if (EnsureCurrentFrameVisibleCore()) InvalidateFrameViewport();
    }

    private bool EnsureCurrentFrameVisibleCore() => EnsureCurrentFrameVisibleCore(CreateLayout());

    private bool EnsureCurrentFrameVisibleCore(TimelineLayout layout)
    {
        if (!IsHandleCreated && Width <= 0) return false;
        var previousFirstVisibleFrame = _firstVisibleFrame;
        var capacity = VisibleFrameCapacity(layout);
        var nextFirstVisibleFrame = ResolveCurrentFrameViewportStart(
            _currentFrame,
            _firstVisibleFrame,
            capacity,
            StartFrame,
            MaximumFirstVisibleFrame(layout),
            _isPlaying);
        if (previousFirstVisibleFrame == nextFirstVisibleFrame) return false;
        // ResolveCurrentFrameViewportStart already clamped to this layout.
        _firstVisibleFrame = nextFirstVisibleFrame;
        SyncAudioWindow(layout);
        return true;
    }

    internal static int ResolveCurrentFrameViewportStart(
        int currentFrame,
        int firstVisibleFrame,
        int visibleFrameCapacity,
        int startFrame,
        int maximumFirstVisibleFrame,
        bool playing)
    {
        var minimum = Math.Min(startFrame, maximumFirstVisibleFrame);
        var maximum = Math.Max(startFrame, maximumFirstVisibleFrame);
        var capacity = Math.Max(1, visibleFrameCapacity);
        var first = Math.Clamp(firstVisibleFrame, minimum, maximum);
        long next = first;
        if (currentFrame < first)
        {
            next = currentFrame;
        }
        else if ((long)currentFrame >= (long)first + capacity)
        {
            var leadingColumns = playing ? Math.Max(1, capacity / 4) : capacity - 1;
            next = (long)currentFrame - leadingColumns;
        }

        return (int)Math.Clamp(next, minimum, maximum);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_blackArrow is { } arrow)
            {
                _blackArrow = null;
                Cursor = Cursors.Default;
                arrow.Cursor.Dispose();
                arrow.Handle.Dispose();
            }
            _blackArrowMove?.Cursor.Dispose();
            _blackArrowMove?.Handle.Dispose();
            _blackArrowMove = null;
            if (_timeline is not null)
            {
                _timeline.Changed -= HandleTimelineChanged;
                _timeline.TabGroupsChanged -= HandleTabGroupsChanged;
            }
            _frameSelectionAutoScrollTimer.Stop();
            _frameSelectionAutoScrollTimer.Dispose();
            _frameWidthCommitTimer.Stop();
            _frameWidthCommitTimer.Dispose();
            _commandFeedbackTimer.Stop();
            _commandFeedbackTimer.Dispose();
            _layerFeedbackTimer.Stop();
            _layerFeedbackTimer.Dispose();
            _layerDragScrollTimer.Stop();
            _layerDragScrollTimer.Dispose();
            _editingHighlightTimer.Stop();
            _editingHighlightTimer.Dispose();
            ClearPlayheadStrips();
            _rulerFont.Dispose();
            _playheadFont.Dispose();
            _headerIconCache.Dispose();
            _layerContextMenu.Dispose();
            _frameContextMenu.Dispose();
            DisposeTabGroupUi();
            _layerControlToolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private bool _paintingTimelineWindow;

    protected override void OnPaint(PaintEventArgs e)
    {
        using var navigationTrace = NavigationTrace.Measure("PaintTimeline");
        base.OnPaint(e);
        var dirty = e.ClipRectangle;
        if (!_paintingTimelineWindow || dirty.Width <= 0 || dirty.Height <= 0)
        {
            // Printing and off-screen capture already supply their own surface
            // and can have a non-rectangular clipping region.
            PaintTimeline(e.Graphics, dirty, ClientRectangle, preview: false);
            return;
        }
        // PaintEventArgs exposes the WM_PAINT DC directly. Let listeners see
        // base.OnPaint first, without forcing a GDI+ window Graphics on a hit.
        if (TryPaintPlayheadStrip(e, e, dirty)) return;
        using var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, dirty);
        buffer.Graphics.SetClip(dirty);
        PaintTimeline(buffer.Graphics, dirty, ClientRectangle, preview: false);
        buffer.Render();
    }

    private void PaintTimeline(Graphics graphics, Rectangle paintBounds, Rectangle bounds, bool preview)
        => PaintTimelineLayers(graphics, paintBounds, bounds, preview, retainedFrame: null);

    private void PaintTimelineLayers(Graphics graphics, Rectangle paintBounds, Rectangle bounds, bool preview,
        int? retainedFrame)
    {
        using (var backgroundBrush = new SolidBrush(BackColor))
        {
            FillAlignedRectangle(graphics, backgroundBrush, paintBounds);
        }
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var content = GetDockContentBounds(bounds.Size);
        if (content.Height == 0)
        {
            DrawDockFrame(graphics, bounds, content);
            return;
        }

        var clip = Rectangle.Intersect(paintBounds, content);
        var state = graphics.Save();
        graphics.SetClip(content, CombineMode.Intersect);
        var layout = CreateLayout(content);
        UpdateEditingHighlightAnimation();
        DrawShell(graphics, layout, clip);
        if (retainedFrame is { } destination && destination != CurrentFrame)
        {
            // Idle preparation is limited to the unparented layout without
            // hover, onion-skin handles or a visible time readout.
            DrawRulerForFrame(graphics, layout, clip, destination);
            DrawTrackRows(graphics, layout, clip);
        }
        else DrawParentingTimelineContent(graphics, layout, clip);
        DrawLayerFeedback(graphics, layout);
        DrawCommandFeedback(graphics, layout);
        if (retainedFrame is { } frame)
            DrawPlayheadFrameLabel(graphics, layout, frame, PlayheadColor, PlayheadAccentColor);
        else DrawPlayhead(graphics, layout);
        if (clip.Bottom > layout.ScrollTop) DrawHorizontalScroll(graphics, layout);
        DrawMotionParenting(graphics, layout);
        DrawGutterDivider(graphics, layout);
        if (SystemInformation.HighContrast && clip.Top < HeaderHeight) DrawHeaderDividers(graphics);
        if (preview) PaintResizeHeader(graphics);
        else _gridAudioDrop.Draw(graphics);
        graphics.Restore(state);
        DrawDockFrame(graphics, bounds, content);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Disposing || IsDisposed) return;
        if (Visible && Parent is not null && _timeline is not null)
        {
            _headerLayoutKey = null;
            LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
        }
        UpdateEditingHighlightAnimation();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        UpdateEditingHighlightAnimation();
        Invalidate();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        ClearPlayheadStrips();
        _editingHighlightTimer.Stop();
        _editingHighlightTimestamp = 0;
        _pendingDockHeight = null;
        _dockLayoutQueued = false;
        if (_draggingHeightResize)
        {
            _draggingHeightResize = false;
            ReleaseResizePreview();
            HeightResizeCompleted?.Invoke(false);
        }
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message message)
    {
        const int paint = 0x000F;
        if (message.Msg == paint && !_paintingTimelineWindow)
        {
            _paintingTimelineWindow = true;
            try { base.WndProc(ref message); }
            finally { _paintingTimelineWindow = false; }
            return;
        }
        const int windowPositionChanging = 0x0046;
        const int noSize = 0x0001;
        const int noCopyBits = 0x0100;
        if (message.Msg == windowPositionChanging && message.LParam != IntPtr.Zero)
        {
            var flagsOffset = IntPtr.Size * 2 + sizeof(int) * 4;
            var flags = Marshal.ReadInt32(message.LParam, flagsOffset);
            if ((flags & noSize) == 0)
            {
                Marshal.WriteInt32(message.LParam, flagsOffset, flags | noCopyBits);
            }
        }
        base.WndProc(ref message);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        _rowHeight = ScaleTimelineMetric(RowHeightFor(_frameHeightPreset));
        RefreshBlackArrowCursor();
        base.OnHandleCreated(e);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        _rowHeight = ScaleTimelineMetric(RowHeightFor(_frameHeightPreset));
        base.OnDpiChangedAfterParent(e);
        RefreshBlackArrowCursor();
        RefreshTimelineForHeightResize();
        EnsureActiveTrackVisible();
    }

    private void RefreshBlackArrowCursor()
    {
        if (_blackArrowDpi == DeviceDpi) return;
        var previous = _blackArrow;
        var previousMove = _blackArrowMove;
        var wasMoving = previousMove is { } move && ReferenceEquals(Cursor, move.Cursor);
        var wasUsingBlackArrow = previous is null || Cursor == BlackArrowCursor;
        _blackArrow = StageControl.CreateSelectionArrowCursor(
            whiteArrow: false, StageControl.SelectionArrowCursorFeedback.None, DeviceDpi);
        _blackArrowDpi = DeviceDpi;
        _blackArrowMove = null;
        if (wasMoving) Cursor = BlackArrowMoveCursor;
        else if (wasUsingBlackArrow) Cursor = BlackArrowCursor;
        previous?.Cursor.Dispose();
        previous?.Handle.Dispose();
        previousMove?.Cursor.Dispose();
        previousMove?.Handle.Dispose();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_timeline is null) return;
        if (_draggingHeightResize)
        {
            // The preview already clamped the first track for these bounds. The actual
            // header controls are laid out once when the preview is released.
            if (_resizePreview is not null && _applyingDockBounds) return;
            RefreshTimelineForHeightResize();
            return;
        }
        RefreshOnionSkinControls();
        EnsureCurrentFrameVisible();
        EnsureActiveTrackVisible();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (IsOverDockGrip(e.Location))
        {
            if (e.Button == MouseButtons.Left) BeginHeightResize(MousePosition.Y);
            return;
        }
        if (!DockContentBounds.Contains(e.Location)) return;
        if (HandleMotionParentingMouseDown(e)) return;
        if (!TabGroupBarBounds().Contains(e.Location)) _focusedTabGroupId = null;
        if (e.Button == MouseButtons.Left && TryBeginLoopRangeDrag(e.Location, CreateLayout())) return;
        if (e.Button == MouseButtons.Left && GutterSplitterBounds(CreateLayout()).Contains(e.Location))
        {
            BeginGutterSplitterDrag(e.Location);
            return;
        }
        if (e.Button == MouseButtons.Right)
        {
            if (TryShowTabGroupContextMenu(e.Location)) return;
            ShowContextMenu(e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        Focus();
        var layout = CreateLayout();
        if (TryBeginOnionSkinRangeDrag(e.Location, layout)) return;
        if (TryHandleHeaderClick(e.Location, layout)) return;
        if (TryHandleHorizontalScrollMouseDown(e.Location, layout)) return;
        if ((ModifierKeys & (Keys.Control | Keys.Shift)) == Keys.None
            && TryBeginFrameTransform(e.Location, layout))
        {
            return;
        }

        if (TryGetTrackIndex(e.Location, layout, out var trackIndex))
        {
            if (e.X < layout.TrackLeft)
            {
                var controlOffset = e.X - LayerControlsLeft(LayerGutterRight(layout));
                if (IsSceneShotTrack(trackIndex) && controlOffset is >= 0 and < LockColumnRight)
                {
                    ShotSwitchRequested?.Invoke(_timeline.Tracks[trackIndex].TargetId, controlOffset >= VisibilityColumnWidth);
                    return;
                }
                if (_shotFilterActive)
                {
                    if (IsTrackEditableInCurrentPresentation(trackIndex))
                    {
                        SelectLayerTrack(trackIndex, ModifierKeys);
                        SetFrameSelection([], null);
                    }

                    return;
                }

                if (controlOffset is >= 0 and < VisibilityColumnWidth)
                {
                    if (IsTrackLayer(trackIndex))
                    {
                        PrepareLayerTrackAction(trackIndex);
                        SetSelectedTrackVisibility(!IsTrackExplicitlyVisible(trackIndex));
                    }
                    else if (SetTrackVisibility(trackIndex, !IsTrackExplicitlyVisible(trackIndex)))
                    {
                        Invalidate();
                        LayerVisibilityChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
                else if (controlOffset is >= VisibilityColumnWidth and < LockColumnRight)
                {
                    PrepareLayerTrackAction(trackIndex);
                    if (ChunkTrackDepth(trackIndex) is var chunkDepth && chunkDepth >= 0) ChunkDepthLockRequested?.Invoke(chunkDepth);
                    else if (IsTrackLayer(trackIndex)) LayerLockRequested?.Invoke(this, EventArgs.Empty);
                }
                else if (controlOffset is >= LockColumnRight and < LayerControlsWidth)
                {
                    PrepareLayerTrackAction(trackIndex);
                    if (IsTrackLayer(trackIndex)) LayerOutlineRequested?.Invoke(this, EventArgs.Empty);
                }
                else if (IsLayerGroupDisclosureHit(trackIndex, e.Location, layout))
                {
                    _groupDisclosureClickLocation = e.Location;
                    _groupDisclosureClickTick = Environment.TickCount64;
                    SetActiveTrack(trackIndex);
                    if (IsCollapsedTabGroupRow(trackIndex)) ToggleAllTabGroupCollapsed();
                    else ToggleTrackGroupCollapsed(trackIndex);
                }
                else
                {
                    var pressedTrackId = _timeline.Tracks[trackIndex].Id;
                    SelectLayerTrack(trackIndex, ModifierKeys);
                    // Layer-name clicks resume editing this row at the playhead; an old frame
                    // selection would otherwise keep the editing highlight on another layer.
                    SetFrameSelection([], null);
                    if ((ModifierKeys & (Keys.Control | Keys.Shift)) == Keys.None
                        && TryGetTrackIndex(e.Location, CreateLayout(), out var pressedIndex)
                        && IsTrackLayer(pressedIndex) && _timeline.Tracks[pressedIndex].Id == pressedTrackId)
                    {
                        var dragSize = SystemInformation.DragSize;
                        _layerDragThreshold = new Rectangle(e.X - dragSize.Width / 2,
                            e.Y - dragSize.Height / 2, dragSize.Width, dragSize.Height);
                        _draggedLayerTrackId = pressedTrackId;
                        Capture = true;
                    }
                }
                return;
            }

            SelectLayerTrack(trackIndex, Keys.None);
            if (_sceneDefinition is not null && IsTrackFolder(trackIndex))
            {
                SetFrameSelection([], null);
                return;
            }
            BeginFrameSelection(trackIndex, FrameFromX(e.X, layout), ModifierKeys);
            Cursor = BlackArrowCursor;
            _draggingFrameSelection = true;
            _frameSelectionDragEnd = new TimelineFrameCell(_timeline.Tracks[trackIndex].Id, FrameFromX(e.X, layout));
            _frameSelectionPointer = e.Location;
            Capture = true;
            return;
        }

        if (layout.RulerBounds.Contains(e.Location) && e.X >= layout.TrackLeft)
        {
            ClearSelectionFromEmptyArea(notifyStage: true);
            Cursor = BlackArrowCursor;
            _draggingPlayhead = true;
            Capture = true;
            CurrentFrame = FrameFromX(e.X, layout);
            return;
        }

        ClearSelectionFromEmptyArea(notifyStage: true);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (!DockContentBounds.Contains(e.Location)) return;
        var layout = CreateLayout();
        if (MotionParentingColumnWidth > 0 && MotionParentColumnBounds(layout).Contains(e.Location)) return;
        if (e.Button != MouseButtons.Left) return;
        if (IsGroupDisclosureDoubleClick(e.Location)) return;
        if (_shotFilterActive) return;
        var controlOffset = e.X - LayerControlsLeft(LayerGutterRight(layout));
        if (controlOffset is >= LockColumnRight and < LayerControlsWidth && TryGetTrackIndex(e.Location, layout, out var trackIndex))
        {
            if (!IsTrackLayer(trackIndex)) return;
            PrepareLayerTrackAction(trackIndex);
            LayerColorRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (controlOffset < 0 && TryGetTrackIndex(e.Location, layout, out trackIndex))
        {
            if (!IsTrackLayer(trackIndex)) return;
            PrepareLayerTrackAction(trackIndex);
            LayerRenameRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool IsGroupDisclosureDoubleClick(Point location)
    {
        if (_groupDisclosureClickLocation is not { } previousLocation) return false;
        _groupDisclosureClickLocation = null;
        var elapsed = Environment.TickCount64 - _groupDisclosureClickTick;
        var tolerance = SystemInformation.DoubleClickSize;
        return elapsed >= 0
            && elapsed <= SystemInformation.DoubleClickTime
            && Math.Abs(location.X - previousLocation.X) <= tolerance.Width / 2
            && Math.Abs(location.Y - previousLocation.Y) <= tolerance.Height / 2;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_draggingHeightResize)
        {
            UpdateHeightResize(MousePosition.Y);
            return;
        }
        if (IsOverDockGrip(e.Location) && !Capture)
        {
            ClearMotionParentHover();
            ClearTimelineHover();
            Cursor = CanStartHeightResize?.Invoke() != false ? Cursors.SizeNS : BlackArrowCursor;
            return;
        }
        if (HandleMotionParentingMouseMove(e.Location)) return;
        if (HandleTabGroupDragMove(e.Location)) return;

        if (_draggingGutterSplitter)
        {
            UpdateGutterSplitterDrag(e.X);
            return;
        }

        var layout = CreateLayout();
        if (_draggingLoopRangeEdge != LoopRangeEdge.None)
        {
            Cursor = Cursors.SizeWE;
            UpdateLoopRangeDrag(e.X, layout);
            return;
        }
        if (_draggingFrameTransform)
        {
            HandleFrameTransformPointerMove(e.Location, layout);
            return;
        }

        if (_draggingFrameSelection)
        {
            HandleFrameSelectionPointerMove(e.Location, layout);
            return;
        }

        if (_draggingHorizontalScroll)
        {
            DragHorizontalScroll(e.X, layout);
            return;
        }

        if (_draggingOnionSkinRangeHandle != TimelineOnionSkinRangeHandle.None)
        {
            Cursor = Cursors.SizeWE;
            UpdateOnionSkinRangeDrag(e.X, layout);
            return;
        }

        if (!_draggingLayer && _draggedLayerTrackId is { } pressedTrackId)
        {
            if (_layerDragThreshold.Contains(e.Location)) return;
            var sourceIndex = TrackIndexForId(pressedTrackId);
            if (sourceIndex < 0 || !IsTrackLayer(sourceIndex) || VisibleTrackPosition(sourceIndex) < 0)
            {
                EndMouseDrag(canceled: true);
                return;
            }
            BeginLayerDrag(sourceIndex, e.Y, layout);
        }
        if (_draggingLayer)
        {
            _layerDragPointerY = e.Y;
            var targetChanged = UpdateLayerDragTarget(layout);
            var wantsScroll = e.Y < layout.RowTop || e.Y >= layout.RowBottom;
            if (wantsScroll && !_layerDragScrollTimer.Enabled) _layerDragScrollTimer.Start();
            else if (!wantsScroll) _layerDragScrollTimer.Stop();
            Cursor = BlackArrowMoveCursor;
            if (targetChanged) InvalidateLayerDragRows(layout);
            return;
        }

        if (_draggingPlayhead)
        {
            if (e.X < layout.TrackLeft)
            {
                SetFirstVisibleFrame(_firstVisibleFrame - PlayheadEdgeScrollFrames(layout.TrackLeft - e.X, layout));
            }
            else if (e.X >= layout.TrackRight)
            {
                SetFirstVisibleFrame(_firstVisibleFrame + PlayheadEdgeScrollFrames(e.X - layout.TrackRight + 1, layout));
            }

            CurrentFrame = FrameFromX(e.X, layout);
            return;
        }


        if (HitTestLoopRangeEdge(e.Location, layout) != LoopRangeEdge.None)
        {
            ClearTimelineHover();
            Cursor = Cursors.SizeWE;
            return;
        }
        if (GutterSplitterBounds(layout).Contains(e.Location))
        {
            if (!_hoveringGutterSplitter)
            {
                ClearTimelineHover();
                _hoveringGutterSplitter = true;
                Invalidate(GutterSplitterBounds(layout));
            }

            Cursor = Cursors.SizeWE;
            return;
        }

        ClearGutterSplitterHover(layout);
        UpdateHover(e.Location, layout);
        UpdateLayerControlToolTip(e.Location, layout);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ClearMotionParentHover();
        if (!Capture) Cursor = BlackArrowCursor;
        ClearTimelineHover();
    }

    private void ClearTimelineHover()
    {
        var hoverLayout = CreateLayout();
        ClearGutterSplitterHover(hoverLayout);
        SetHorizontalScrollHover(hoverLayout, false);
        SetLayerControlToolTip("");
        var previousFrame = _hoverFrame;
        var previousTrack = _hoverTrack;
        var previousOnionSkinHandle = _hoveredOnionSkinRangeHandle;
        var previousHeaderCommand = _hoveredHeaderCommand;
        var previousFrameTransformHandle = _hoveredFrameTransformHandle;
        var previousTabGroup = _hoveredTabGroupId;
        if (previousFrame < 0
            && previousTrack < 0
            && previousOnionSkinHandle == TimelineOnionSkinRangeHandle.None
            && previousHeaderCommand == HeaderCommand.None
            && previousFrameTransformHandle == TimelineFrameTransformMode.None
            && previousTabGroup is null)
        {
            return;
        }

        var layout = CreateLayout();
        _hoveredOnionSkinRangeHandle = TimelineOnionSkinRangeHandle.None;
        _hoveredHeaderCommand = HeaderCommand.None;
        _hoverFrame = -1;
        _hoverTrack = -1;
        _hoveringLayerGutter = false;
        _hoveredFrameTransformHandle = TimelineFrameTransformMode.None;
        _hoveredTabGroupId = null;
        SetTabGroupToolTip("");
        InvalidateHoverTransition(
            layout,
            previousFrame,
            previousTrack,
            previousOnionSkinHandle,
            previousHeaderCommand);
        InvalidateFrameTransformHandle(layout, previousFrameTransformHandle);
        if (previousTabGroup is not null) Invalidate(TabGroupBarBounds());
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape && EndLoopRangeDrag(commit: false))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (HandleMotionParentingKeyDown(e)) return;
        if (TryHandleTabGroupKey(e)) return;
        if (e.Control && e.KeyCode == Keys.A)
        {
            SelectAllVisibleLayerTracks();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode == Keys.Apps || e.Shift && e.KeyCode == Keys.F10)
        {
            if (_shotFilterActive)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            var layout = CreateLayout();
            var activeTrack = GetActiveTrackIndex();
            var visiblePosition = VisibleTrackPosition(activeTrack);
            if (activeTrack >= 0 && visiblePosition >= 0)
            {
                PrepareLayerTrackAction(activeTrack);
                var row = Math.Clamp(visiblePosition - _firstVisibleTrack, 0, Math.Max(0, VisibleTrackCapacity(layout) - 1));
                _layerContextMenu.Show(this, new Point(ScaleTimelineMetric(12), layout.RowTop + row * _rowHeight + _rowHeight / 2));
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
        }
        if (e.KeyCode == Keys.Escape && _draggingGutterSplitter)
        {
            _gutterWidth = _gutterSplitterStartWidth;
            EndGutterSplitterDrag();
            RefreshOnionSkinControls();
            Invalidate();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode == Keys.Escape && _draggedLayerTrackId is not null)
        {
            EndMouseDrag(canceled: true);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode == Keys.Escape && _draggingFrameTransform)
        {
            EndMouseDrag(canceled: true);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.Shift && e.KeyCode == Keys.F2 && GetActiveTrackIndex() >= 0 && SelectedLayerCount <= 1)
        {
            if (_shotFilterActive)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            LayerRenameRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode is Keys.Left or Keys.Right && ToggleTrackGroupCollapsedFromKeyboard(e.KeyCode == Keys.Left))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode != Keys.Escape || _draggingOnionSkinRangeHandle == TimelineOnionSkinRangeHandle.None) return;
        EndMouseDrag(canceled: true);
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void SetHorizontalScrollHover(TimelineLayout layout, bool hovered)
    {
        if (_horizontalScrollHovered == hovered) return;
        _horizontalScrollHovered = hovered;
        Invalidate(GetHorizontalScrollGeometry(layout).Bounds);
    }

    private void UpdateHover(Point location, TimelineLayout layout)
    {
        SetHorizontalScrollHover(layout, location.Y >= layout.ScrollTop && location.Y < layout.ContentBottom
            && location.X >= layout.TrackLeft && location.X < layout.TrackRight);
        var onRow = TryGetTrackIndex(location, layout, out var track);
        var frame = layout.RulerBounds.Contains(location) || onRow && layout.GridBounds.Contains(location)
            ? FrameFromX(location.X, layout) : -1;

        var onionSkinHandle = HitTestOnionSkinRangeHandle(location, layout);
        var headerCommand = HeaderCommandAt(location, layout);
        var frameTransformHandle = (ModifierKeys & (Keys.Control | Keys.Shift)) == Keys.None
            ? HitTestFrameSelectionTransformHandle(location, layout) : TimelineFrameTransformMode.None;
        var previousTabGroup = _hoveredTabGroupId;
        UpdateTabGroupHover(location, layout);
        Cursor = frameTransformHandle != TimelineFrameTransformMode.None
            ? CursorForFrameTransform(frameTransformHandle)
            : onionSkinHandle != TimelineOnionSkinRangeHandle.None ? Cursors.SizeWE
            : headerCommand != HeaderCommand.None || _hoveredTabGroupId is not null ? Cursors.Hand
            : BlackArrowCursor;
        var overGutter = onRow && layout.GutterBounds.Contains(location);
        if (_hoveringLayerGutter != overGutter)
        {
            _hoveringLayerGutter = overGutter;
            if (track == _hoverTrack) InvalidateHoverLabel(layout, track);
        }
        if (frame == _hoverFrame
            && track == _hoverTrack
            && onionSkinHandle == _hoveredOnionSkinRangeHandle
            && headerCommand == _hoveredHeaderCommand
            && frameTransformHandle == _hoveredFrameTransformHandle
            && string.Equals(previousTabGroup, _hoveredTabGroupId, StringComparison.Ordinal))
        {
            return;
        }
        var previousFrame = _hoverFrame;
        var previousTrack = _hoverTrack;
        var previousOnionSkinHandle = _hoveredOnionSkinRangeHandle;
        var previousHeaderCommand = _hoveredHeaderCommand;
        var previousFrameTransformHandle = _hoveredFrameTransformHandle;
        _hoverFrame = frame;
        _hoverTrack = track;
        _hoveredOnionSkinRangeHandle = onionSkinHandle;
        _hoveredHeaderCommand = headerCommand;
        _hoveredFrameTransformHandle = frameTransformHandle;
        InvalidateHoverTransition(
            layout,
            previousFrame,
            previousTrack,
            previousOnionSkinHandle,
            previousHeaderCommand);
        if (previousFrameTransformHandle != frameTransformHandle)
        {
            InvalidateFrameTransformHandle(layout, previousFrameTransformHandle);
            InvalidateFrameTransformHandle(layout, frameTransformHandle);
        }
    }

    private void InvalidateFrameTransformHandle(TimelineLayout layout, TimelineFrameTransformMode mode)
    {
        if (mode is TimelineFrameTransformMode.None or TimelineFrameTransformMode.Move) return;
        var selection = GetFrameSelectionTransformBounds(layout, _selectedFrameCells);
        if (!selection.IsEmpty) InvalidateSelectionArea(layout, FrameTransformHandleBounds(selection, mode));
    }

    private void InvalidateHoverTransition(
        TimelineLayout layout,
        int previousFrame,
        int previousTrack,
        TimelineOnionSkinRangeHandle previousOnionSkinHandle,
        HeaderCommand previousHeaderCommand)
    {
        if (previousTrack != _hoverTrack || previousFrame != _hoverFrame)
        {
            InvalidateHoverCell(layout, previousFrame, previousTrack, previousFrame != _hoverFrame);
            InvalidateHoverCell(layout, _hoverFrame, _hoverTrack, previousFrame != _hoverFrame);
            if (previousTrack != _hoverTrack)
            {
                InvalidateHoverLabel(layout, previousTrack);
                InvalidateHoverLabel(layout, _hoverTrack);
            }
        }
        if (previousOnionSkinHandle != _hoveredOnionSkinRangeHandle)
        {
            InvalidateOnionSkinHandle(layout, previousOnionSkinHandle);
            InvalidateOnionSkinHandle(layout, _hoveredOnionSkinRangeHandle);
        }
        if (previousHeaderCommand != _hoveredHeaderCommand)
        {
            InvalidateHeaderCommand(layout, previousHeaderCommand);
            InvalidateHeaderCommand(layout, _hoveredHeaderCommand);
        }
    }

    private void InvalidateHoverLabel(TimelineLayout layout, int trackIndex)
    {
        var row = VisibleTrackPosition(trackIndex) - _firstVisibleTrack;
        if (row < 0 || row >= VisibleTrackCapacity(layout)) return;
        var y = layout.RowTop + row * _rowHeight;
        Invalidate(Rectangle.FromLTRB(DockContentBounds.Left, y, LayerGutterRight(layout), Math.Min(y + _rowHeight, layout.RowBottom)));
    }

    private void InvalidateHoverCell(TimelineLayout layout, int frame, int trackIndex, bool rulerChanged)
    {
        var column = frame - _firstVisibleFrame;
        if (frame < 0 || column < 0 || column >= VisibleFrameDrawCount(layout)) return;

        var left = layout.TrackLeft + column * _frameCellWidth;
        if (rulerChanged) Invalidate(new Rectangle(left, FrameRulerTop, _frameCellWidth + 1, RulerBandHeight));
        if (trackIndex < 0) return;

        var visibleRow = VisibleTrackPosition(trackIndex) - _firstVisibleTrack;
        if (visibleRow < 0 || visibleRow >= VisibleTrackCapacity(layout)) return;
        var top = layout.RowTop + visibleRow * _rowHeight;
        Invalidate(new Rectangle(
            left,
            top,
            _frameCellWidth + 1,
            Math.Min(_rowHeight, layout.RowBottom - top)));
    }

    private void InvalidateOnionSkinHandle(
        TimelineLayout layout,
        TimelineOnionSkinRangeHandle handle)
    {
        if (handle == TimelineOnionSkinRangeHandle.None) return;
        Invalidate(Rectangle.Inflate(OnionSkinRangeHandleBounds(handle, layout), 2, 2));
    }

    private void InvalidateHeaderCommand(TimelineLayout layout, HeaderCommand command)
    {
        var left = LayerControlsLeft(LayerGutterRight(layout));
        var bounds = command switch
        {
            HeaderCommand.Solo => SoloButtonBounds(layout),
            HeaderCommand.All => AllButtonBounds(layout),
            HeaderCommand.AddLayer => AddLayerButtonBounds(layout),
            HeaderCommand.AddFolderLayer => AddFolderLayerButtonBounds(layout),
            HeaderCommand.AllVisibility => new Rectangle(left, HeaderHeight, VisibilityColumnWidth, RulerHeight),
            HeaderCommand.AllLocks => new Rectangle(left + VisibilityColumnWidth, HeaderHeight, LockColumnWidth, RulerHeight),
            HeaderCommand.AllOutlines => new Rectangle(left + LockColumnRight, HeaderHeight, OutlineColumnWidth, RulerHeight),
            _ => Rectangle.Empty
        };
        if (!bounds.IsEmpty) Invalidate(Rectangle.Inflate(bounds, 1, 1));
    }

    private void UpdateLayerControlToolTip(Point location, TimelineLayout layout)
    {
        if (_hoveredTabGroupId is not null) return;
        if (!_shotFilterActive && TimelineTitleIconBounds().Contains(location))
        {
            SetLayerControlToolTip(UiLocalization.T("Timeline"));
            return;
        }
        if (_shotFilterActive)
        {
            SetLayerControlToolTip(
                location.X < layout.TrackLeft && location.Y >= layout.RowTop
                    ? UiLocalization.T("Camera track")
                    : "");
            return;
        }

        var headerCommand = HeaderCommandAt(location, layout);
        if (headerCommand != HeaderCommand.None)
        {
            var headerText = headerCommand switch
            {
                HeaderCommand.AddLayer => "Add layer",
                HeaderCommand.AddFolderLayer => "Add folder layer",
                HeaderCommand.Solo => "Show only the selected layer",
                HeaderCommand.All => "Show all layers",
                HeaderCommand.AllVisibility => AreAllLayersVisible() ? "Hide all layers" : "Show all layers",
                HeaderCommand.AllLocks => AreAllLayersLocked() ? "Unlock all layers" : "Lock all layers",
                HeaderCommand.AllOutlines => AreAllLayersOutlined()
                    ? "Show all layers normally"
                    : "Show all layers as outlines",
                _ => "Layer controls"
            };
            SetLayerControlToolTip(UiLocalization.T(headerText));
            return;
        }

        var controlOffset = location.X - LayerControlsLeft(LayerGutterRight(layout));
        if (location.X >= LayerGutterRight(layout) || !TryGetTrackIndex(location, layout, out var track))
        {
            SetLayerControlToolTip("");
            return;
        }
        if (controlOffset is < 0 or >= LayerControlsWidth)
        {
            var overName = controlOffset < 0 && location.X >= GetTrackLabelLeft(track) + ScaleTimelineMetric(18);
            SetLayerControlToolTip(overName ? GetPresentedTrackName(track) : "");
            return;
        }

        var text = controlOffset < VisibilityColumnWidth
            ? "Show or hide layer"
            : controlOffset < LockColumnRight
                ? "Lock or unlock layer"
                : "Show layer as outline; double-click to change color";
        SetLayerControlToolTip(UiLocalization.T(text));
    }

    private void SetLayerControlToolTip(string text)
    {
        if (string.Equals(_layerControlToolTipText, text, StringComparison.Ordinal)) return;
        _layerControlToolTipText = text;
        _layerControlToolTip.SetToolTip(this, text);
    }

    /// <summary>
    /// Grab strip around the gutter's right edge, where the layer-name column meets the frames.
    /// <para>
    /// It runs from just below the tab-group row down to the scroll bar, so the grab follows the seam
    /// where the operator actually sees it. The rows it crosses keep their name labels clear of the
    /// edge, so the strip does not sit on top of the text that in-place renaming needs.
    /// </para>
    /// </summary>
    private Rectangle GutterSplitterBounds(TimelineLayout layout)
    {
        var grab = Math.Max(2, ScaleTimelineMetric(GutterSplitterGrabLogical));
        var top = Math.Clamp(HeaderHeight, 0, Math.Max(0, Height));
        var bottom = Math.Clamp(Math.Max(top, layout.ScrollTop), top, Math.Max(0, Height));
        return new Rectangle(Math.Max(0, layout.TrackLeft - grab), top, grab * 2, Math.Max(0, bottom - top));
    }

    /// <summary>Everything below the pinned toolbar header; only this band changes with the gutter.</summary>
    private Rectangle BelowHeaderBounds() =>
        new(0, Math.Min(HeaderHeight, Math.Max(0, Height)), Width, Math.Max(0, Height - HeaderHeight));

    private void ClearGutterSplitterHover(TimelineLayout layout)
    {
        if (!_hoveringGutterSplitter) return;
        _hoveringGutterSplitter = false;
        Invalidate(GutterSplitterBounds(layout));
    }

    private void BeginGutterSplitterDrag(Point location)
    {
        _draggingGutterSplitter = true;
        _gutterSplitterStartWidth = _gutterWidth;
        // Drag by delta from the grab point: snapping the width straight to the cursor x would make
        // the seam jump by up to the grab strip's half-width the instant the drag starts.
        _gutterSplitterStartX = location.X;
        Capture = true;
        Cursor = Cursors.SizeWE;
        Invalidate(BelowHeaderBounds());
    }

    private void UpdateGutterSplitterDrag(int x)
    {
        var available = Math.Max(MinimumGutterWidth, DockContentBounds.Width - _frameCellWidth * 5 - MotionParentingColumnWidth);
        var next = Math.Clamp(
            _gutterSplitterStartWidth + (x - _gutterSplitterStartX),
            MinimumGutterWidth,
            Math.Min(MaximumGutterWidth, available));
        if (next == _gutterWidth) return;
        _gutterWidth = next;
        LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
        // Nothing above the header band depends on the gutter any more, so repainting just that band
        // keeps the pinned chrome perfectly still while the column slides.
        Invalidate(BelowHeaderBounds());
    }

    private void EndGutterSplitterDrag()
    {
        if (!_draggingGutterSplitter) return;
        _draggingGutterSplitter = false;
        if (Capture) Capture = false;
        Cursor = BlackArrowCursor;
        Invalidate(BelowHeaderBounds());
    }

    internal void BeginHeightResizeLayout()
    {
        var maxFirst = MaximumFirstVisibleTrack(CreateLayout());
        _heightResizePinnedToLastLayer = maxFirst > 0 && _firstVisibleTrack == maxFirst;
        _draggingHeightResize = true;
    }

    internal void RefreshTimelineForHeightResize()
    {
        if (_timeline is null) return;
        var layout = CreateLayout();
        LayoutHeaderControls(layout, IsOnionSkinControlsAvailable());
        ClampResizeTrackScroll(layout);
        Invalidate();
    }

    private void ClampResizeTrackScroll(TimelineLayout layout)
    {
        var maxFirst = MaximumFirstVisibleTrack(layout);
        _firstVisibleTrack = _draggingHeightResize && _heightResizePinnedToLastLayer
            ? maxFirst : Math.Clamp(_firstVisibleTrack, 0, maxFirst);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_draggingHeightResize && e.Button == MouseButtons.Left)
        {
            UpdateHeightResize(MousePosition.Y);
            EndHeightResize(canceled: false);
            return;
        }
        if (CompleteMotionParentingDrag(e)) return;
        if (e.Button != MouseButtons.Left) return;
        if (_draggingLoopRangeEdge != LoopRangeEdge.None)
        {
            UpdateLoopRangeDrag(e.X, CreateLayout());
            EndLoopRangeDrag(commit: true);
            return;
        }
        if (CompleteTabGroupDrag(e.Location)) return;
        if (_draggingGutterSplitter)
        {
            EndGutterSplitterDrag();
            return;
        }

        // Windows can coalesce the last move into the button-up message.
        if (_draggingPlayhead) CurrentFrame = FrameFromX(e.X, CreateLayout());
        if (_draggingFrameSelection) UpdateFrameSelectionFromPointer(e.Location);
        if (_draggingFrameTransform) UpdateFrameTransformFromPointer(e.Location, CreateLayout());
        CommitLayerDrag();
        EndMouseDrag(canceled: false);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            if (EndHeightResize(canceled: false)) return;
            EndLoopRangeDrag(commit: false);
            CancelMotionParentingDrag();
            CancelTabGroupDrag();
            EndMouseDrag(canceled: true);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_draggingLoopRangeEdge != LoopRangeEdge.None
            || e.Delta == 0 || e is HandledMouseEventArgs { Handled: true }) return;

        var modifiers = ModifierKeys;
        var scrollsFrames = (modifiers & Keys.Shift) != 0;
        if (scrollsFrames != _wheelScrollsFrames) _wheelRemainder = 0;
        _wheelScrollsFrames = scrollsFrames;
        var (trackDelta, frameDelta) = ResolveWheelScrollDeltas(e.Delta, modifiers, ref _wheelRemainder);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;

        var previousViewport = (_firstVisibleTrack, _firstVisibleFrame);
        if (trackDelta != 0) SetFirstVisibleTrack(_firstVisibleTrack + trackDelta);
        if (frameDelta != 0) SetFirstVisibleFrame(_firstVisibleFrame + frameDelta);
        if (!Capture && previousViewport != (_firstVisibleTrack, _firstVisibleFrame)
            && !HandleMotionParentingMouseMove(e.Location))
        {
            var layout = CreateLayout();
            UpdateHover(e.Location, layout);
            UpdateLayerControlToolTip(e.Location, layout);
        }
    }

    internal static (int TrackDelta, int FrameDelta) ResolveWheelScrollDeltas(int delta, Keys modifiers, ref int remainder)
    {
        var total = remainder + delta;
        var deltaPerNotch = SystemInformation.MouseWheelScrollDelta;
        var notches = total / deltaPerNotch;
        remainder = total % deltaPerNotch;
        return (modifiers & Keys.Shift) != 0 ? (0, -notches * 3) : (-notches, 0);
    }

    private bool TryHandleHeaderClick(Point point, TimelineLayout layout)
    {
        if (TryHandleTabGroupClick(point)) return true;
        if (_shotFilterActive)
        {
            if (point.Y < HeaderHeight
                && (AddLayerButtonBounds(layout).Contains(point)
                    || AddFolderLayerButtonBounds(layout).Contains(point)
                    || SoloButtonBounds(layout).Contains(point)
                    || SoloUnlockButtonBounds(layout).Contains(point)
                    || AllButtonBounds(layout).Contains(point)))
            {
                return true;
            }

            return point.Y >= HeaderHeight
                && point.Y < layout.RowTop
                && point.X < layout.TrackLeft;
        }

        if (AddLayerButtonBounds(layout).Contains(point))
        {
            AddLayerRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        if (CanAddFolderLayer && AddFolderLayerButtonBounds(layout).Contains(point))
        {
            AddFolderLayerRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        if (SoloButtonBounds(layout).Contains(point))
        {
            SoloActiveTrack();
            return true;
        }

        if (AllButtonBounds(layout).Contains(point))
        {
            ShowAllTracks();
            return true;
        }

        if (point.Y >= HeaderHeight && point.Y < layout.RowTop)
        {
            var controlOffset = point.X - LayerControlsLeft(LayerGutterRight(layout));
            if (controlOffset is >= 0 and < VisibilityColumnWidth)
            {
                AllLayerVisibilityRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }

            if (controlOffset is >= VisibilityColumnWidth and < LockColumnRight)
            {
                AllLayerLocksRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }

            if (controlOffset is >= LockColumnRight and < LayerControlsWidth)
            {
                AllLayerOutlinesRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }
        }

        return false;
    }

    private bool TryHandleHorizontalScrollMouseDown(Point point, TimelineLayout layout)
    {
        var scroll = GetHorizontalScrollGeometry(layout);
        if (!scroll.Bounds.Contains(point)) return false;

        if (scroll.DecreaseButton.Contains(point))
        {
            SetFirstVisibleFrame(_firstVisibleFrame - 1);
        }
        else if (scroll.IncreaseButton.Contains(point))
        {
            SetFirstVisibleFrame(_firstVisibleFrame + 1);
        }
        else if (scroll.Thumb.Contains(point) && scroll.MaxValue > 0)
        {
            _draggingHorizontalScroll = true;
            Invalidate(scroll.Bounds);
            _horizontalScrollDragOffset = point.X - scroll.Thumb.Left;
            Capture = true;
        }
        else if (point.X < scroll.Thumb.Left)
        {
            SetFirstVisibleFrame(_firstVisibleFrame - VisibleFrameCapacity(layout));
        }
        else if (point.X > scroll.Thumb.Right)
        {
            SetFirstVisibleFrame(_firstVisibleFrame + VisibleFrameCapacity(layout));
        }

        return true;
    }

    private void DragHorizontalScroll(int mouseX, TimelineLayout layout)
    {
        var scroll = GetHorizontalScrollGeometry(layout);
        var travel = scroll.Track.Width - scroll.Thumb.Width;
        if (scroll.MaxValue <= 0 || travel <= 0) return;
        var thumbX = Math.Clamp(mouseX - _horizontalScrollDragOffset, scroll.Track.Left, scroll.Track.Right - scroll.Thumb.Width);
        var ratio = (thumbX - scroll.Track.Left) / (double)travel;
        SetFirstVisibleFrame(StartFrame + (int)Math.Round(ratio * scroll.MaxValue));
    }

    private bool UpdateLayerDragTarget(TimelineLayout layout)
    {
        if (layout.RowBottom <= layout.RowTop) return false;
        var pointerY = Math.Clamp(_layerDragPointerY, layout.RowTop, layout.RowBottom - 1);
        if (!TryGetTrackIndex(new Point(0, pointerY), layout, out var trackIndex)) return false;
        var placement = LayerDropPlacementFor(trackIndex, pointerY, layout);
        if (_layerDropTrack == trackIndex && _layerDropPlacement == placement) return false;
        _layerDropTrack = trackIndex;
        _layerDropPlacement = placement;
        RetargetLayerDragPreview();
        return true;
    }

    private void TickLayerDragScroll()
    {
        if (!_draggingLayer)
        {
            _layerDragScrollTimer.Stop();
            return;
        }

        var layout = CreateLayout();
        var delta = _layerDragPointerY < layout.RowTop ? -1
            : _layerDragPointerY >= layout.RowBottom ? 1 : 0;
        if (delta == 0)
        {
            _layerDragScrollTimer.Stop();
            return;
        }

        var previousFirstVisibleTrack = _firstVisibleTrack;
        SetFirstVisibleTrack(_firstVisibleTrack + delta, invalidate: false);
        if (_firstVisibleTrack == previousFirstVisibleTrack)
        {
            _layerDragScrollTimer.Stop();
            return;
        }
        UpdateLayerDragTarget(layout);
        InvalidateLayerDragRows(layout);
    }

    private void BeginLayerDrag(int trackIndex, int pointerY, TimelineLayout layout)
    {
        ClearLayerDragPreview();
        _draggingLayer = true;
        _draggedLayerTrackId = _timeline.Tracks[trackIndex].Id;
        _layerDropTrack = trackIndex;
        _layerDropPlacement = TimelineLayerDropPlacement.Before;
        _layerDragPointerY = pointerY;
        _layerDragTrackIds.UnionWith(ResolveLayerMoveTrackIds(trackIndex));
        RetargetLayerDragPreview();
        Capture = true;
        Cursor = BlackArrowMoveCursor;
        InvalidateLayerDragRows(layout);
    }

    private void RetargetLayerDragPreview()
    {
        _layerDragPreviewValid = _draggingLayer
            && !string.IsNullOrWhiteSpace(_draggedLayerTrackId)
            && _layerDropTrack >= 0
            && _layerDropTrack < TrackCount
            && IsTrackLayer(_layerDropTrack)
            && !_layerDragTrackIds.Contains(_timeline.Tracks[_layerDropTrack].Id);
    }

    internal HashSet<string> ResolveLayerMoveTrackIds(int rootTrackIndex, bool includeOwningMask = false)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (rootTrackIndex < 0 || rootTrackIndex >= TrackCount) return result;
        result.Add(_timeline.Tracks[rootTrackIndex].Id);

        var drawingScene = LayerHierarchyScene();
        var rootLayer = GetTrackLayerIndex(rootTrackIndex);
        if (drawingScene is null || rootLayer < 0) return result;

        var maskIds = HierarchyMaskIds(drawingScene);
        HashSet<int> movingLayers;
        if (drawingScene.GetLayerKind(rootLayer) != DrawingLayerKind.Folder)
        {
            movingLayers = [rootLayer];
            if (drawingScene.GetLayerKind(rootLayer) == DrawingLayerKind.Mask)
            {
                var rootLayerId = drawingScene.LayerIds[rootLayer];
                for (var layer = 0; layer < drawingScene.LayerCount; layer++)
                {
                    if (layer < maskIds.Length && string.Equals(maskIds[layer], rootLayerId, StringComparison.Ordinal))
                    {
                        movingLayers.Add(layer);
                    }
                }
            }
            else if (includeOwningMask && maskIds[rootLayer].Length > 0
                && Array.IndexOf(drawingScene.LayerIds, maskIds[rootLayer]) is var maskLayer && maskLayer >= 0)
            {
                movingLayers.Add(maskLayer);
            }
        }
        else
        {
            var layerById = new Dictionary<string, int>(drawingScene.LayerCount, StringComparer.Ordinal);
            for (var layer = 0; layer < drawingScene.LayerCount; layer++)
            {
                layerById.TryAdd(drawingScene.LayerIds[layer], layer);
            }

            var children = new List<int>?[drawingScene.LayerCount];
            var linkedMasks = new List<int>?[drawingScene.LayerCount];
            for (var layer = 0; layer < drawingScene.LayerCount; layer++)
            {
                if (layer < drawingScene.LayerParentIds.Length
                    && layerById.TryGetValue(drawingScene.LayerParentIds[layer], out var parent))
                {
                    (children[parent] ??= []).Add(layer);
                }
                if (layer >= maskIds.Length || !layerById.TryGetValue(maskIds[layer], out var mask))
                {
                    continue;
                }
                (linkedMasks[layer] ??= []).Add(mask);
                (linkedMasks[mask] ??= []).Add(layer);
            }

            movingLayers = [rootLayer];
            var pending = new Queue<int>();
            pending.Enqueue(rootLayer);
            while (pending.Count > 0)
            {
                var current = pending.Dequeue();
                if (children[current] is { } childLayers)
                {
                    foreach (var child in childLayers)
                    {
                        if (movingLayers.Add(child)) pending.Enqueue(child);
                    }
                }
                if (linkedMasks[current] is { } linkedLayers)
                {
                    foreach (var linkedLayer in linkedLayers)
                    {
                        if (movingLayers.Add(linkedLayer)) pending.Enqueue(linkedLayer);
                    }
                }
            }
        }

        for (var trackIndex = 0; trackIndex < TrackCount; trackIndex++)
        {
            if (movingLayers.Contains(GetTrackLayerIndex(trackIndex))) result.Add(_timeline.Tracks[trackIndex].Id);
        }
        return result;
    }

    private void InvalidateLayerDragRows(TimelineLayout layout)
    {
        if (layout.RowBottom <= layout.RowTop || layout.TrackRight <= 0) return;
        Invalidate(Rectangle.FromLTRB(0, layout.RowTop, layout.TrackRight, layout.RowBottom));
    }

    private void ClearLayerDragPreview()
    {
        _layerDragTrackIds.Clear();
        _layerDragPreviewValid = false;
    }

    private void EndMouseDrag(bool canceled = false)
    {
        if (_draggingOnionSkinRangeHandle != TimelineOnionSkinRangeHandle.None)
        {
            if (canceled) OnionSkinRangeInteractionCanceled?.Invoke(this, EventArgs.Empty);
            else OnionSkinRangeInteractionCompleted?.Invoke(this, EventArgs.Empty);
        }

        var frameTransformOldVisualBounds = Rectangle.Empty;
        if (_draggingFrameTransform)
        {
            var transformLayout = CreateLayout();
            frameTransformOldVisualBounds = UnionFrameTransformBounds(
                transformLayout,
                _frameTransformSourceCells,
                _frameTransformPreviewCells);
        }

        if (_draggingFrameTransform && !canceled) CommitFrameTransform();

        var selectionNotificationPending = _frameSelectionNotificationPending;
        var selectionFramePending = _frameSelectionFramePending;
        var playheadScrubWasActive = _draggingPlayhead;
        _frameSelectionNotificationPending = false;
        _frameSelectionFramePending = false;
        _frameSelectionDragEnd = null;
        _draggingPlayhead = false;
        _draggingFrameSelection = false;
        _frameSelectionAutoScrollTimer.Stop();
        var frameTransformWasActive = _draggingFrameTransform;
        _draggingFrameTransform = false;
        var layerDragWasActive = _draggingLayer;
        _draggingLayer = false;
        if (_draggingHorizontalScroll)
        {
            _draggingHorizontalScroll = false;
            var scroll = GetHorizontalScrollGeometry(CreateLayout());
            _horizontalScrollHovered = scroll.Bounds.Contains(PointToClient(MousePosition));
            Invalidate(scroll.Bounds);
        }
        _draggingOnionSkinRangeHandle = TimelineOnionSkinRangeHandle.None;
        _frameTransformMode = TimelineFrameTransformMode.None;
        _frameTransformChanged = false;
        _frameTransformSourceCells = [];
        _frameTransformVisibleTrackIds = [];
        _frameTransformPairs = [];
        _frameTransformPreviewCells = [];
        _previewBounds = null;
        _selectionBlocks = null;
        _hoveredFrameTransformHandle = TimelineFrameTransformMode.None;
        _draggedLayerTrackId = null;
        _layerDropTrack = -1;
        _layerDropPlacement = TimelineLayerDropPlacement.Before;
        _layerDragScrollTimer.Stop();
        ClearLayerDragPreview();
        if (layerDragWasActive)
        {
            Cursor = BlackArrowCursor;
            InvalidateLayerDragRows(CreateLayout());
        }
        else if (frameTransformWasActive)
        {
            Cursor = BlackArrowCursor;
            InvalidateFrameSelectionTransformBounds(CreateLayout(), frameTransformOldVisualBounds);
        }
        if (Capture) Capture = false;
        // Set the document frame before resolving selected content at that frame.
        // Capture loss retains the last preview, just as an ordinary selection drag does.
        if (selectionFramePending) CurrentFrameChanged?.Invoke(this, EventArgs.Empty);
        if (selectionNotificationPending)
        {
            UpdateSelectedTweenFromFrameSelection();
            FrameSelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        if (playheadScrubWasActive) PlayheadScrubCompleted?.Invoke(this, EventArgs.Empty);
    }

    private bool TryBeginFrameTransform(Point location, TimelineLayout layout)
    {
        if (_context is SceneBlockChunkTimeline) return false;
        var handle = HitTestFrameSelectionTransformHandle(location, layout);
        if (handle == TimelineFrameTransformMode.None) return false;

        var sourceCells = SelectedCells();
        if (sourceCells.Count == 0) return false;
        var visibleTrackIds = VisibleTrackIndices()
            .Select(trackIndex => _timeline.Tracks[trackIndex].Id)
            .ToArray();
        if (!TryResolveFrameSelectionBounds(sourceCells, visibleTrackIds, out var bounds)) return false;

        _draggingFrameTransform = true;
        _frameTransformMode = handle;
        _frameTransformChanged = false;
        _frameTransformSourceCells = sourceCells.ToArray();
        _frameTransformVisibleTrackIds = visibleTrackIds;
        _frameTransformOriginalBounds = bounds;
        _frameTransformPreviewBounds = bounds;
        _frameTransformPointer = location;
        _frameTransformStartFrame = FrameFromX(location.X, layout);
        _frameTransformStartTrackPosition = ResolveFrameTransformTrackPosition(location, layout, visibleTrackIds.Length);
        // The initial preview is the selection itself. Mapping is only needed after crossing a cell.
        _frameTransformPairs = [];
        _frameTransformPreviewCells = [];
        _selectionBlocks = null;
        _hoveredFrameTransformHandle = TimelineFrameTransformMode.None;
        Capture = true;
        Cursor = CursorForFrameTransform(handle);
        InvalidateFrameSelectionTransformBounds(layout);
        return true;
    }

    private void HandleFrameTransformPointerMove(Point location, TimelineLayout layout)
    {
        _frameTransformPointer = location;
        var verticalDelta = ResolveFrameSelectionVerticalScrollDelta(location.Y, layout.GridBounds);
        var horizontalDelta = ResolveFrameTransformHorizontalScrollDelta(location.X, layout.GridBounds);
        if (verticalDelta == 0 && horizontalDelta == 0)
        {
            _frameSelectionAutoScrollTimer.Stop();
        }
        else if (!_frameSelectionAutoScrollTimer.Enabled)
        {
            _frameSelectionAutoScrollTimer.Start();
        }

        UpdateFrameTransformFromPointer(location, layout);
    }

    private bool AutoScrollFrameTransform(Point location)
    {
        var layout = CreateLayout();
        var verticalDelta = FrameDragEdgeScrollTracks(location.Y, layout);
        var horizontalDelta = FrameDragEdgeScrollFrames(location.X, layout);
        if (verticalDelta == 0 && horizontalDelta == 0) return false;

        var previousFirstVisibleTrack = _firstVisibleTrack;
        var previousFirstVisibleFrame = _firstVisibleFrame;
        if (verticalDelta != 0) SetFirstVisibleTrack(_firstVisibleTrack + verticalDelta);
        if (horizontalDelta != 0) SetFirstVisibleFrame(_firstVisibleFrame + horizontalDelta);
        if (_firstVisibleTrack == previousFirstVisibleTrack && _firstVisibleFrame == previousFirstVisibleFrame) return false;

        UpdateFrameTransformFromPointer(location, CreateLayout());
        return true;
    }

    internal static int ResolveFrameTransformHorizontalScrollDelta(int pointerX, Rectangle gridBounds)
    {
        if (gridBounds.Width <= 0) return 0;
        if (pointerX < gridBounds.Left) return -1;
        return pointerX >= gridBounds.Right ? 1 : 0;
    }

    private void UpdateFrameTransformFromPointer(Point location, TimelineLayout layout)
    {
        if (!_draggingFrameTransform || _frameTransformVisibleTrackIds.Length == 0) return;

        var pointerFrame = FrameFromX(location.X, layout);
        var pointerTrackPosition = ResolveFrameTransformTrackPosition(
            location,
            layout,
            _frameTransformVisibleTrackIds.Length);
        if (_frameTransformMode != TimelineFrameTransformMode.Move)
        {
            // Scale handles straddle the selection edge, so at grab time the cell under the pointer
            // sits one past a right or bottom edge. Resolve the edge from the drag delta instead of
            // the raw cell, otherwise a one-cell drag would extend the selection by two frames.
            pointerFrame = ResolveFrameTransformHandleFrame(pointerFrame);
            pointerTrackPosition = ResolveFrameTransformHandleTrack(pointerTrackPosition);
        }
        var targetBounds = ResolveFrameTransformTargetBounds(
            _frameTransformOriginalBounds,
            _frameTransformMode,
            pointerFrame,
            pointerTrackPosition,
            _frameTransformStartFrame,
            _frameTransformStartTrackPosition,
            StartFrame,
            Math.Max(_frameTransformOriginalBounds.LastFrame, MaximumSelectableFrame(layout)),
            0,
            _frameTransformVisibleTrackIds.Length - 1);
        if (_frameTransformPreviewBounds == targetBounds) return;
        InvalidateSelectionArea(layout, GetFrameSelectionTransformBounds(layout, PresentedFrameCells));
        _frameTransformPreviewBounds = targetBounds;
        _frameTransformPairs = ResolveFrameTransformCells(
            _frameTransformSourceCells,
            _frameTransformVisibleTrackIds,
            _frameTransformOriginalBounds,
            targetBounds,
            _frameTransformMode);

        _frameTransformPreviewCells = _frameTransformPairs.Select(pair => pair.Destination).ToHashSet();
        _previewBounds = null;
        _selectionBlocks = null;
        _frameTransformChanged = !_frameTransformPreviewCells.SetEquals(_frameTransformSourceCells);
        InvalidateFrameSelectionTransformBounds(layout);
    }

    private int ResolveFrameTransformTrackPosition(
        Point location,
        TimelineLayout layout,
        int visibleTrackCount)
    {
        if (visibleTrackCount <= 0 || layout.GridBounds.Height <= 0) return -1;
        var y = Math.Clamp(location.Y, layout.GridBounds.Top, layout.GridBounds.Bottom - 1);
        var offset = Math.Clamp((y - layout.RowTop) / _rowHeight, 0, Math.Max(0, VisibleTrackCapacity(layout) - 1));
        return Math.Clamp(_firstVisibleTrack + offset, 0, visibleTrackCount - 1);
    }

    private int ResolveFrameTransformHandleFrame(int pointerFrame)
    {
        var anchor = _frameTransformMode is TimelineFrameTransformMode.ScaleRight
            or TimelineFrameTransformMode.ScaleTopRight
            or TimelineFrameTransformMode.ScaleBottomRight
            ? _frameTransformOriginalBounds.LastFrame
            : _frameTransformOriginalBounds.FirstFrame;
        return ClampInt(
            (long)anchor + pointerFrame - _frameTransformStartFrame,
            int.MinValue,
            int.MaxValue);
    }

    private int ResolveFrameTransformHandleTrack(int pointerTrackPosition)
    {
        if (pointerTrackPosition < 0 || _frameTransformStartTrackPosition < 0)
        {
            return pointerTrackPosition;
        }

        var anchor = _frameTransformMode is TimelineFrameTransformMode.ScaleBottom
            or TimelineFrameTransformMode.ScaleBottomRight
            or TimelineFrameTransformMode.ScaleBottomLeft
            ? _frameTransformOriginalBounds.LastTrackPosition
            : _frameTransformOriginalBounds.FirstTrackPosition;
        return ClampInt(
            (long)anchor + pointerTrackPosition - _frameTransformStartTrackPosition,
            int.MinValue,
            int.MaxValue);
    }

    private void CommitFrameTransform()
    {
        if (!_frameTransformChanged || _frameTransformPairs.Count == 0) return;
        FrameTransformRequested?.Invoke(
            this,
            new TimelineFrameTransformRequestedEventArgs(
                _frameTransformMode,
                _frameTransformPairs));
    }

    private TimelineFrameTransformMode HitTestFrameSelectionTransformHandle(
        Point location,
        TimelineLayout layout)
    {
        if (_context is SceneBlockChunkTimeline || !layout.GridBounds.Contains(location)
            || !TryResolveVisibleFrameSelectionBounds(_selectedFrameCells, out var selection))
        {
            return TimelineFrameTransformMode.None;
        }

        var bounds = GetFrameSelectionTransformBounds(layout, selection);
        if (bounds.IsEmpty || !layout.GridBounds.IntersectsWith(bounds)) return TimelineFrameTransformMode.None;

        var horizontalResizable = selection.FrameCount > 1;
        var verticalResizable = selection.TrackCount > 1;
        foreach (var candidate in FrameTransformHandleModes)
        {
            var isHorizontal = candidate is TimelineFrameTransformMode.ScaleLeft
                or TimelineFrameTransformMode.ScaleRight
                or TimelineFrameTransformMode.ScaleTopLeft
                or TimelineFrameTransformMode.ScaleTopRight
                or TimelineFrameTransformMode.ScaleBottomRight
                or TimelineFrameTransformMode.ScaleBottomLeft;
            var isVertical = candidate is TimelineFrameTransformMode.ScaleTopLeft
                or TimelineFrameTransformMode.ScaleTopRight
                or TimelineFrameTransformMode.ScaleBottomRight
                or TimelineFrameTransformMode.ScaleBottomLeft;
            if (isHorizontal && !horizontalResizable || isVertical && !verticalResizable) continue;
            if (FrameTransformHandleBounds(bounds, candidate).Contains(location)) return candidate;
        }

        // A gap inside a disjoint selection, or the cell next to a border, starts a new selection.
        return TryGetTrackIndex(location, layout, out var track) && IsTrackEditableInCurrentPresentation(track)
            && _selectedFrameCells.Contains(new TimelineFrameCell(_timeline.Tracks[track].Id, FrameFromX(location.X, layout)))
            ? TimelineFrameTransformMode.Move
            : TimelineFrameTransformMode.None;
    }

    private static bool TryResolveFrameSelectionBounds(
        IReadOnlyList<TimelineFrameCell> cells,
        IReadOnlyList<string> visibleTrackIds,
        out TimelineFrameSelectionBounds bounds)
    {
        bounds = default;
        if (cells.Count == 0 || visibleTrackIds.Count == 0) return false;

        var positions = new Dictionary<string, int>(visibleTrackIds.Count, StringComparer.Ordinal);
        for (var index = 0; index < visibleTrackIds.Count; index++) positions.TryAdd(visibleTrackIds[index], index);

        var hasCell = false;
        var firstFrame = int.MaxValue;
        var lastFrame = int.MinValue;
        var firstTrackPosition = int.MaxValue;
        var lastTrackPosition = int.MinValue;
        foreach (var cell in cells)
        {
            if (!positions.TryGetValue(cell.TrackId, out var trackPosition)) continue;
            hasCell = true;
            firstFrame = Math.Min(firstFrame, cell.Frame);
            lastFrame = Math.Max(lastFrame, cell.Frame);
            firstTrackPosition = Math.Min(firstTrackPosition, trackPosition);
            lastTrackPosition = Math.Max(lastTrackPosition, trackPosition);
        }

        if (!hasCell) return false;
        bounds = new TimelineFrameSelectionBounds(firstFrame, lastFrame, firstTrackPosition, lastTrackPosition);
        return true;
    }

    private void ResetFrameSelectionGeometry()
    {
        _selectionBounds = null;
        _previewBounds = null;
        _selectionBlocks = null;
    }

    private bool TryResolveVisibleFrameSelectionBounds(
        IReadOnlyCollection<TimelineFrameCell> cells,
        out TimelineFrameSelectionBounds bounds)
    {
        bounds = default;
        if (cells.Count == 0) return false;
        EnsureTimelineStructureCache();
        var cached = ReferenceEquals(cells, _selectedFrameCells) ? _selectionBounds
            : ReferenceEquals(cells, _frameTransformPreviewCells) ? _previewBounds : null;
        if (cached is { } current)
        {
            bounds = current;
            return true;
        }

        var hasCell = false;
        var firstFrame = int.MaxValue;
        var lastFrame = int.MinValue;
        var firstTrackPosition = int.MaxValue;
        var lastTrackPosition = int.MinValue;
        foreach (var cell in cells)
        {
            if (!_trackIndicesByIdCache.TryGetValue(cell.TrackId, out var trackIndex)
                || (uint)trackIndex >= (uint)_visibleTrackPositionsCache.Length)
            {
                continue;
            }

            var trackPosition = _visibleTrackPositionsCache[trackIndex];
            if (trackPosition < 0 || cell.Frame < StartFrame) continue;
            hasCell = true;
            firstFrame = Math.Min(firstFrame, cell.Frame);
            lastFrame = Math.Max(lastFrame, cell.Frame);
            firstTrackPosition = Math.Min(firstTrackPosition, trackPosition);
            lastTrackPosition = Math.Max(lastTrackPosition, trackPosition);
        }

        if (!hasCell) return false;
        bounds = new TimelineFrameSelectionBounds(firstFrame, lastFrame, firstTrackPosition, lastTrackPosition);
        if (ReferenceEquals(cells, _selectedFrameCells)) _selectionBounds = bounds;
        if (ReferenceEquals(cells, _frameTransformPreviewCells)) _previewBounds = bounds;
        return true;
    }

    internal static TimelineFrameSelectionBounds ResolveFrameTransformTargetBounds(
        TimelineFrameSelectionBounds original,
        TimelineFrameTransformMode mode,
        int pointerFrame,
        int pointerTrackPosition,
        int moveStartFrame,
        int moveStartTrackPosition,
        int minimumFrame,
        int maximumFrame,
        int minimumTrackPosition,
        int maximumTrackPosition)
    {
        if (mode == TimelineFrameTransformMode.None) return original;

        var firstFrame = original.FirstFrame;
        var lastFrame = original.LastFrame;
        var firstTrackPosition = original.FirstTrackPosition;
        var lastTrackPosition = original.LastTrackPosition;
        var frameLowerBound = Math.Min(minimumFrame, maximumFrame);
        var frameUpperBound = Math.Max(minimumFrame, maximumFrame);
        var trackLowerBound = Math.Min(minimumTrackPosition, maximumTrackPosition);
        var trackUpperBound = Math.Max(minimumTrackPosition, maximumTrackPosition);
        minimumFrame = frameLowerBound;
        maximumFrame = frameUpperBound;
        minimumTrackPosition = trackLowerBound;
        maximumTrackPosition = trackUpperBound;

        if (mode == TimelineFrameTransformMode.Move)
        {
            var maximumFirstFrame = Math.Max(minimumFrame, maximumFrame - original.FrameCount + 1);
            var maximumFirstTrack = Math.Max(minimumTrackPosition, maximumTrackPosition - original.TrackCount + 1);
            firstFrame = ClampInt(
                (long)original.FirstFrame + pointerFrame - moveStartFrame,
                minimumFrame,
                maximumFirstFrame);
            lastFrame = firstFrame + original.FrameCount - 1;
            firstTrackPosition = ClampInt(
                (long)original.FirstTrackPosition + pointerTrackPosition - moveStartTrackPosition,
                minimumTrackPosition,
                maximumFirstTrack);
            lastTrackPosition = firstTrackPosition + original.TrackCount - 1;
            return new TimelineFrameSelectionBounds(firstFrame, lastFrame, firstTrackPosition, lastTrackPosition);
        }

        var hasLeft = mode is TimelineFrameTransformMode.ScaleLeft
            or TimelineFrameTransformMode.ScaleTopLeft
            or TimelineFrameTransformMode.ScaleBottomLeft;
        var hasRight = mode is TimelineFrameTransformMode.ScaleRight
            or TimelineFrameTransformMode.ScaleTopRight
            or TimelineFrameTransformMode.ScaleBottomRight;
        var hasTop = mode is TimelineFrameTransformMode.ScaleTop
            or TimelineFrameTransformMode.ScaleTopLeft
            or TimelineFrameTransformMode.ScaleTopRight;
        var hasBottom = mode is TimelineFrameTransformMode.ScaleBottom
            or TimelineFrameTransformMode.ScaleBottomRight
            or TimelineFrameTransformMode.ScaleBottomLeft;

        if (hasLeft) firstFrame = Math.Clamp(pointerFrame, minimumFrame, lastFrame);
        if (hasRight) lastFrame = Math.Clamp(pointerFrame, firstFrame, maximumFrame);
        if (hasTop) firstTrackPosition = Math.Clamp(pointerTrackPosition, minimumTrackPosition, lastTrackPosition);
        if (hasBottom) lastTrackPosition = Math.Clamp(pointerTrackPosition, firstTrackPosition, maximumTrackPosition);
        return new TimelineFrameSelectionBounds(firstFrame, lastFrame, firstTrackPosition, lastTrackPosition);
    }

    internal static IReadOnlyList<TimelineFrameTransformCell> ResolveFrameTransformCells(
        IReadOnlyList<TimelineFrameCell> sourceCells,
        IReadOnlyList<string> visibleTrackIds,
        TimelineFrameSelectionBounds original,
        TimelineFrameSelectionBounds target,
        TimelineFrameTransformMode mode)
    {
        if (sourceCells.Count == 0 || visibleTrackIds.Count == 0 || mode == TimelineFrameTransformMode.None) return [];

        var positions = new Dictionary<string, int>(visibleTrackIds.Count, StringComparer.Ordinal);
        for (var index = 0; index < visibleTrackIds.Count; index++) positions.TryAdd(visibleTrackIds[index], index);
        var byDestination = new Dictionary<TimelineFrameCell, TimelineFrameTransformCell>(sourceCells.Count);
        if (mode == TimelineFrameTransformMode.Move)
        {
            var frameOffset = (long)target.FirstFrame - original.FirstFrame;
            var trackOffset = target.FirstTrackPosition - original.FirstTrackPosition;
            foreach (var source in sourceCells)
            {
                if (!positions.TryGetValue(source.TrackId, out var sourceTrackPosition)) continue;
                var destinationTrackPosition = sourceTrackPosition + trackOffset;
                var destinationFrame = (long)source.Frame + frameOffset;
                if ((uint)destinationTrackPosition >= (uint)visibleTrackIds.Count
                    || destinationFrame < 0
                    || destinationFrame > int.MaxValue)
                {
                    continue;
                }

                var destination = new TimelineFrameCell(
                    visibleTrackIds[destinationTrackPosition],
                    (int)destinationFrame);
                byDestination.TryAdd(destination, new TimelineFrameTransformCell(source, destination));
            }
            return byDestination.Values.ToArray();
        }

        var sourceByCoordinate = new Dictionary<(int TrackPosition, int Frame), TimelineFrameCell>(sourceCells.Count);
        foreach (var source in sourceCells)
        {
            if (positions.TryGetValue(source.TrackId, out var position))
                sourceByCoordinate.TryAdd((position, source.Frame), source);
        }
        for (var trackPosition = target.FirstTrackPosition; trackPosition <= target.LastTrackPosition; trackPosition++)
        {
            var sourceTrackPosition = MapScaledCoordinate(
                trackPosition,
                target.FirstTrackPosition,
                target.LastTrackPosition,
                original.FirstTrackPosition,
                original.LastTrackPosition);
            for (var frame = target.FirstFrame; frame <= target.LastFrame; frame++)
            {
                var sourceFrame = MapScaledCoordinate(
                    frame,
                    target.FirstFrame,
                    target.LastFrame,
                    original.FirstFrame,
                    original.LastFrame);
                if (!sourceByCoordinate.TryGetValue((sourceTrackPosition, sourceFrame), out var source)) continue;
                var destination = new TimelineFrameCell(visibleTrackIds[trackPosition], frame);
                byDestination.TryAdd(destination, new TimelineFrameTransformCell(source, destination));
            }
        }

        foreach (var source in sourceCells)
        {
            if (!positions.TryGetValue(source.TrackId, out var sourceTrackPosition)) continue;
            var destinationTrackPosition = MapScaledCoordinate(
                sourceTrackPosition,
                original.FirstTrackPosition,
                original.LastTrackPosition,
                target.FirstTrackPosition,
                target.LastTrackPosition);
            var destinationFrame = MapScaledCoordinate(
                source.Frame,
                original.FirstFrame,
                original.LastFrame,
                target.FirstFrame,
                target.LastFrame);
            if ((uint)destinationTrackPosition >= (uint)visibleTrackIds.Count) continue;
            var destination = new TimelineFrameCell(visibleTrackIds[destinationTrackPosition], destinationFrame);
            byDestination.TryAdd(destination, new TimelineFrameTransformCell(source, destination));
        }

        return byDestination.Values.ToArray();
    }

    private static int MapScaledCoordinate(
        int coordinate,
        int targetFirst,
        int targetLast,
        int sourceFirst,
        int sourceLast)
    {
        var targetSpan = Math.Max(1L, (long)targetLast - targetFirst);
        var sourceSpan = Math.Max(1L, (long)sourceLast - sourceFirst);
        var targetOffset = Math.Clamp((long)coordinate - targetFirst, 0, targetSpan);
        return ClampInt(
            sourceFirst + (targetOffset * sourceSpan + targetSpan / 2) / targetSpan,
            Math.Min(sourceFirst, sourceLast),
            Math.Max(sourceFirst, sourceLast));
    }

    private static int ClampInt(long value, int minimum, int maximum)
    {
        return (int)Math.Clamp(value, (long)Math.Min(minimum, maximum), (long)Math.Max(minimum, maximum));
    }

    private Cursor CursorForFrameTransform(TimelineFrameTransformMode mode)
    {
        return mode switch
        {
            TimelineFrameTransformMode.Move => BlackArrowMoveCursor,
            TimelineFrameTransformMode.ScaleLeft or TimelineFrameTransformMode.ScaleRight => Cursors.SizeWE,
            TimelineFrameTransformMode.ScaleTop or TimelineFrameTransformMode.ScaleBottom => Cursors.SizeNS,
            TimelineFrameTransformMode.ScaleTopLeft or TimelineFrameTransformMode.ScaleBottomRight => Cursors.SizeNWSE,
            TimelineFrameTransformMode.ScaleTopRight or TimelineFrameTransformMode.ScaleBottomLeft => Cursors.SizeNESW,
            _ => BlackArrowCursor
        };
    }

    private Rectangle FrameTransformHandleBounds(
        Rectangle bounds,
        TimelineFrameTransformMode mode)
    {
        var center = mode switch
        {
            TimelineFrameTransformMode.ScaleTopLeft => new Point(bounds.Left, bounds.Top),
            TimelineFrameTransformMode.ScaleTopRight => new Point(bounds.Right, bounds.Top),
            TimelineFrameTransformMode.ScaleBottomRight => new Point(bounds.Right, bounds.Bottom),
            TimelineFrameTransformMode.ScaleBottomLeft => new Point(bounds.Left, bounds.Bottom),
            TimelineFrameTransformMode.ScaleLeft => new Point(bounds.Left, bounds.Top + bounds.Height / 2),
            TimelineFrameTransformMode.ScaleRight => new Point(bounds.Right, bounds.Top + bounds.Height / 2),
            TimelineFrameTransformMode.ScaleTop => new Point(bounds.Left + bounds.Width / 2, bounds.Top),
            TimelineFrameTransformMode.ScaleBottom => new Point(bounds.Left + bounds.Width / 2, bounds.Bottom),
            _ => Point.Empty
        };
        var size = ScaleTimelineMetric(8);
        var half = size / 2;
        return new Rectangle(center.X - half, center.Y - half, size, size);
    }

    private Rectangle GetFrameSelectionTransformBounds(
        TimelineLayout layout,
        IReadOnlyCollection<TimelineFrameCell> cells)
    {
        if (!TryResolveVisibleFrameSelectionBounds(cells, out var selection))
        {
            return Rectangle.Empty;
        }

        return GetFrameSelectionTransformBounds(layout, selection);
    }

    private Rectangle GetFrameSelectionTransformBounds(
        TimelineLayout layout,
        TimelineFrameSelectionBounds selection)
    {
        var left = (long)layout.TrackLeft
            + ((long)selection.FirstFrame - _firstVisibleFrame) * _frameCellWidth;
        var right = (long)layout.TrackLeft
            + ((long)selection.LastFrame - _firstVisibleFrame + 1) * _frameCellWidth;
        var top = (long)layout.RowTop
            + ((long)selection.FirstTrackPosition - _firstVisibleTrack) * _rowHeight;
        var bottom = (long)layout.RowTop
            + ((long)selection.LastTrackPosition - _firstVisibleTrack + 1) * _rowHeight;
        return Rectangle.FromLTRB(
            ClampInt(left + 1, int.MinValue, int.MaxValue),
            ClampInt(top + 1, int.MinValue, int.MaxValue),
            ClampInt(right - 1, int.MinValue, int.MaxValue),
            ClampInt(bottom - 1, int.MinValue, int.MaxValue));
    }

    private void InvalidateFrameSelectionTransformBounds(
        TimelineLayout layout,
        Rectangle additionalBounds = default)
    {
        var bounds = GetFrameSelectionTransformBounds(layout, PresentedFrameCells);
        if (_draggingFrameTransform && _frameTransformPreviewCells.Count > 0)
        {
            InvalidateSelectionArea(layout, GetFrameSelectionTransformBounds(layout, _selectedFrameCells));
        }
        InvalidateSelectionArea(layout, bounds);
        InvalidateSelectionArea(layout, additionalBounds);
    }

    private HashSet<TimelineFrameCell> PresentedFrameCells =>
        _draggingFrameTransform && _frameTransformPreviewCells.Count > 0 ? _frameTransformPreviewCells : _selectedFrameCells;

    private void InvalidateSelectionArea(TimelineLayout layout, Rectangle bounds)
    {
        if (bounds.IsEmpty) return;
        var margin = ScaleTimelineMetric(10);
        var area = Rectangle.Intersect(layout.GridBounds, Rectangle.Inflate(bounds, margin, margin));
        if (area.Width > 0 && area.Height > 0) Invalidate(area);
    }

    private Rectangle UnionFrameTransformBounds(
        TimelineLayout layout,
        IReadOnlyList<TimelineFrameCell> sourceCells,
        IReadOnlyCollection<TimelineFrameCell> previewCells)
    {
        var sourceBounds = GetFrameSelectionTransformBounds(layout, sourceCells);
        var previewBounds = GetFrameSelectionTransformBounds(layout, previewCells);
        return sourceBounds.IsEmpty
            ? previewBounds
            : previewBounds.IsEmpty
                ? sourceBounds
                : Rectangle.Union(sourceBounds, previewBounds);
    }

    private ToolStripMenuItem CreateContextMenuItem(string text, TimelineCommand command, Keys shortcut)
    {
        var item = new ToolStripMenuItem(text, null, (_, _) => RequestCommand(command))
        {
            ShortcutKeyDisplayString = ShortcutProfiles.FormatGestures(
                ShortcutProfiles.TryCreateGesture(shortcut, out var gesture) ? [gesture] : [])
        };
        return item;
    }

    internal void UpdateShortcutDisplay(ShortcutProfileRecord profile)
    {
        foreach (var (item, commandId) in new (ToolStripMenuItem, string)[]
        {
            (_copyFramesMenuItem, ShortcutCommandIds.Copy),
            (_pasteFramesMenuItem, ShortcutCommandIds.Paste),
            (_insertFramesMenuItem, ShortcutCommandIds.InsertFrame),
            (_deleteFramesMenuItem, ShortcutCommandIds.RemoveFrame),
            (_insertKeyframesMenuItem, ShortcutCommandIds.InsertKeyframe),
            (_insertBlankKeyframesMenuItem, ShortcutCommandIds.InsertBlankKeyframe),
            (_clearKeyframesMenuItem, ShortcutCommandIds.ClearKeyframe)
        })
            item.ShortcutKeyDisplayString = ShortcutProfiles.FormatCommandGestures(profile, commandId);
    }

    private void ShowContextMenu(Point location)
    {
        var layout = CreateLayout();
        if (TryGetTrackIndex(location, layout, out var trackIndex))
        {
            if (location.X < layout.TrackLeft)
            {
                if (!IsTrackEditableInCurrentPresentation(trackIndex)) return;
                PrepareLayerTrackAction(trackIndex);
                _layerContextMenu.Show(this, location);
            }
            else
            {
                var frame = FrameFromX(location.X, layout);
                var cell = new TimelineFrameCell(_timeline.Tracks[trackIndex].Id, frame);
                // 切换活动轨道可能重新绑定时间轴并清空选区。
                if (_selectedFrameCells.Count > 1 && _selectedFrameCells.Contains(cell))
                {
                    _frameContextMenu.Show(this, location);
                    return;
                }

                SelectLayerTrack(trackIndex, Keys.None);
                if (!_selectedFrameCells.Contains(cell)) SetFrameSelection([cell], cell);
                CurrentFrame = frame;
                _frameContextMenu.Show(this, location);
            }

            return;
        }

        if (layout.RulerBounds.Contains(location) && location.X >= layout.TrackLeft)
        {
            CurrentFrame = FrameFromX(location.X, layout);
            _frameContextMenu.Show(this, location);
        }
    }

    private void HandleLayerContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var hasTrack = GetActiveTrackIndex() >= 0;
        var activeTrack = GetActiveTrackIndex();
        var isLayerTrack = hasTrack && IsTrackLayer(activeTrack);
        if (_shotFilterActive && hasTrack && !IsSceneShotTrack(activeTrack))
        {
            hasTrack = false;
            activeTrack = -1;
            isLayerTrack = false;
        }
        var hasLayerContext = hasTrack && isLayerTrack;
        var selectedLayerCount = SelectedLayerCount;
        var hasSingleLayerSelection = selectedLayerCount == 1;
        var allSelectedLayersLocked = selectedLayerCount > 0 && SelectedLayerTrackIndices().All(IsTrackLocked);
        var allSelectedLayersOutlined = selectedLayerCount > 0 && SelectedLayerTrackIndices().All(IsTrackOutlined);
        var activeVisiblePosition = VisibleTrackPosition(activeTrack);
        var visibleTrackCount = VisibleTrackCount();
        _newDrawingLayerMenuItem.Enabled = hasLayerContext && hasSingleLayerSelection;
        _newFolderLayerMenuItem.Enabled = hasLayerContext && hasSingleLayerSelection && CanAddFolderLayer;
        var activeSceneLayer = hasLayerContext && _sceneDefinition is not null
            ? _sceneDefinition.FindLayer(_timeline.Tracks[activeTrack].TargetId)
            : null;
        var canAddSceneMask = activeSceneLayer is
        {
            Kind: SceneLayerKind.Content,
            MaskLayerId: ""
        };
        _newMaskLayerMenuItem.Enabled = hasLayerContext
            && hasSingleLayerSelection
            && (DrawingScene() is not null || canAddSceneMask);
        var canToggleLayerGroup = hasLayerContext && hasSingleLayerSelection && IsTrackCollapsible(activeTrack);
        _toggleFolderMenuItem.Enabled = canToggleLayerGroup;
        var layerGroupName = UiLocalization.T(IsTrackMaskGroup(activeTrack) ? "Mask" : "Folder");
        _toggleFolderMenuItem.Text = IsTrackCollapsed(activeTrack)
            ? $"{UiLocalization.T("Expand")} {layerGroupName}"
            : $"{UiLocalization.T("Collapse")} {layerGroupName}";
        _moveLayerOutOfMaskMenuItem.Enabled = hasLayerContext
            && hasSingleLayerSelection
            && IsTrackMaskedContent(activeTrack);
        _moveLayerUpMenuItem.Enabled = hasLayerContext && hasSingleLayerSelection && activeVisiblePosition > 0;
        _moveLayerDownMenuItem.Enabled = hasLayerContext && hasSingleLayerSelection && activeVisiblePosition >= 0 && activeVisiblePosition < visibleTrackCount - 1;
        var removableLayerCount = SelectedRemovableLayerTargetIds.Count;
        _removeLayersMenuItem.Enabled = hasTrack
            && IsTrackEditableInCurrentPresentation(activeTrack)
            && removableLayerCount > 0;
        _removeLayersMenuItem.Text = removableLayerCount > 1 ? "Delete Selected Layers" : "Delete Layer";
        _showSelectedLayersMenuItem.Enabled = hasLayerContext && selectedLayerCount > 0;
        _hideSelectedLayersMenuItem.Enabled = hasLayerContext && selectedLayerCount > 0;
        _renameLayerMenuItem.Enabled = hasLayerContext && hasSingleLayerSelection;
        _layerColorMenuItem.Enabled = hasLayerContext && selectedLayerCount > 0;
        _layerColorMenuItem.Text = selectedLayerCount > 1 ? "Layer Color for Selected" : "Layer Color";
        _lockLayerMenuItem.Enabled = hasLayerContext && selectedLayerCount > 0
            && (DrawingScene() is not null || _sceneDefinition is not null);
        _lockLayerMenuItem.Text = selectedLayerCount > 1
            ? allSelectedLayersLocked ? "Unlock Selected Layers" : "Lock Selected Layers"
            : allSelectedLayersLocked ? "Unlock Layer" : "Lock Layer";
        _lockLayerMenuItem.Checked = hasLayerContext && allSelectedLayersLocked;
        _outlineLayerMenuItem.Enabled = hasLayerContext && selectedLayerCount > 0;
        _outlineLayerMenuItem.Text = selectedLayerCount > 1
            ? allSelectedLayersOutlined ? "Show Selected Layers Normally" : "Show Selected Layers as Outlines"
            : allSelectedLayersOutlined ? "Show Layer Normally" : "Show Layer as Outline";
        _outlineLayerMenuItem.Checked = hasLayerContext && allSelectedLayersOutlined;
    }

    private void HandleFrameContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_context is SceneBlockChunkTimeline) { e.Cancel = true; return; }
        var hasTrack = IsTrackEditableInCurrentPresentation(GetActiveTrackIndex());
        var commandCells = CommandCells();
        var hasFrames = commandCells.Count > 0;
        var canCreateClassicTween = hasTrack
            && hasFrames
            && CanCreateTween(commandCells, TimelineTweenKind.Classic);
        var canCreateShapeTween = hasTrack
            && hasFrames
            && CanCreateTween(commandCells, TimelineTweenKind.Shape);
        _copyFramesMenuItem.Enabled = hasTrack && hasFrames;
        _pasteFramesMenuItem.Enabled = hasTrack;
        _reverseFramesMenuItem.Enabled = hasTrack && CanReverseFrameSelection(commandCells);
        _insertFramesMenuItem.Enabled = hasTrack && hasFrames;
        _deleteFramesMenuItem.Enabled = hasTrack && hasFrames;
        _insertKeyframesMenuItem.Enabled = hasTrack && hasFrames;
        _insertBlankKeyframesMenuItem.Enabled = hasTrack && hasFrames;
        _convertToKeyframesMenuItem.Enabled = hasTrack && commandCells.Any(cell =>
            _timeline.FindTrack(cell.TrackId) is { } track && cell.Frame >= 0 && cell.Frame < track.Duration
            && (!track.EvaluateExposure(cell.Frame).IsKeyframe || MainForm.IsTimelineTweenInterior(track, cell.Frame)));
        _convertToBlankKeyframesMenuItem.Enabled = hasTrack && commandCells.Any(cell =>
            _timeline.FindTrack(cell.TrackId) is { } track && cell.Frame >= 0 && cell.Frame < track.Duration
            && track.EvaluateExposure(cell.Frame) is not { IsKeyframe: true, HasContent: false });
        _clearFramesMenuItem.Enabled = hasTrack && MainForm.CanClearTimelineFrames(_context, _timeline, commandCells);
        _clearKeyframesMenuItem.Enabled = hasTrack && commandCells.Any(cell =>
            _timeline.FindTrack(cell.TrackId) is { } track
            && track.EvaluateExposure(cell.Frame) is { IsKeyframe: true } exposure
            && !MainForm.IsTimelineTweenInterior(track, cell.Frame)
            && (cell.Frame > 0 || exposure.HasContent));
        _classicTweenMenuItem.Enabled = canCreateClassicTween;
        _shapeTweenMenuItem.Enabled = canCreateShapeTween;
        _removeTweenMenuItem.Enabled = ResolveSingleTweenSelection(_timeline, commandCells, includeDisplayTweens: true) is not null;
    }

    private bool CanCreateTween(
        IReadOnlyList<TimelineFrameCell> cells,
        TimelineTweenKind kind)
    {
        if (cells.Count == 0) return false;

        var trackId = cells[0].TrackId;
        if (cells.Any(cell => !string.Equals(cell.TrackId, trackId, StringComparison.Ordinal))) return false;

        var trackIndex = TrackIndexForId(trackId);
        if (!IsTrackSelectableRow(trackIndex))
        {
            return false;
        }

        var track = _timeline.FindTrack(trackId);
        if (track is null) return false;
        if (!track.TryResolveTweenSpan(
                cells.Min(cell => cell.Frame),
                cells.Max(cell => cell.Frame),
                out var startFrame,
                out var endFrame,
                allowBlankEndpoints: AllowsBlankTweenEndpoints(_sceneDefinition,
                    _sceneDefinition?.DrawingScene ?? DrawingScene(), track.TargetId, kind)))
        {
            return false;
        }

        if (!track.EvaluateExposure(startFrame).HasContent) return track.CanCreateEmptyTween(startFrame, endFrame);

        if (_sceneDefinition is not null)
        {
            return _sceneDefinition.CanCreateTimelineTween(
                track.TargetId,
                startFrame,
                endFrame,
                kind,
                out _);
        }

        var drawingScene = DrawingScene();
        if (drawingScene is null
            || !VectorScene.SupportsTimelineTweenLayer(GetTrackLayerKind(trackIndex), kind))
        {
            return false;
        }
        var layer = Array.IndexOf(drawingScene.LayerIds, track.TargetId);
        if ((uint)layer >= drawingScene.LayerCount) return false;
        return _drawingObjectDefinition is not null
            ? _drawingObjectDefinition.CanCreateTimelineTween(
                layer,
                startFrame,
                endFrame,
                kind,
                out _)
            : drawingScene.CanCreateTimelineTween(
                layer,
                startFrame,
                endFrame,
                kind,
                out _);
    }

    internal static bool AllowsBlankTweenEndpoints(
        SceneDefinition? scene, VectorScene? drawing, string targetId, TimelineTweenKind kind)
    {
        if (scene is not null && scene.FindLayer(targetId)?.Kind != SceneLayerKind.Content) return false;
        var layer = drawing is null ? -1 : Array.IndexOf(drawing.LayerIds, targetId);
        return layer >= 0
            ? VectorScene.SupportsTimelineTweenLayer(drawing!.GetLayerKind(layer), kind)
            : scene is not null && kind == TimelineTweenKind.Classic;
    }

    private void RequestCommand(TimelineCommand command)
    {
        var cells = CommandCells();
        if (cells.Count == 0) return;
        CommandRequested?.Invoke(this, new TimelineCommandRequestedEventArgs(command, cells));
    }

    private void RequestLayerMove(int direction)
    {
        var sourceIndex = GetActiveTrackIndex();
        if (sourceIndex < 0) return;
        var visibleTracks = VisibleTrackIndices();
        var sourcePosition = visibleTracks.IndexOf(sourceIndex);
        if (sourcePosition < 0) return;
        var destinationPosition = Math.Clamp(sourcePosition + direction, 0, visibleTracks.Count - 1);
        if (destinationPosition == sourcePosition) return;
        var destinationIndex = visibleTracks[destinationPosition];
        LayerMoveRequested?.Invoke(this, new TimelineLayerMoveRequestedEventArgs(
            _timeline.Tracks[sourceIndex].Id,
            _timeline.Tracks[destinationIndex].Id,
            direction < 0 ? TimelineLayerDropPlacement.Before : TimelineLayerDropPlacement.After));
    }

    private void CommitLayerDrag()
    {
        if (!_draggingLayer
            || !_layerDragPreviewValid
            || string.IsNullOrWhiteSpace(_draggedLayerTrackId)
            || _layerDropTrack < 0)
        {
            return;
        }
        var sourceIndex = -1;
        for (var index = 0; index < TrackCount; index++)
        {
            if (!string.Equals(_timeline.Tracks[index].Id, _draggedLayerTrackId, StringComparison.Ordinal)) continue;
            sourceIndex = index;
            break;
        }

        if (sourceIndex < 0 || _layerDropTrack >= TrackCount) return;
        var targetTrackId = _timeline.Tracks[_layerDropTrack].Id;
        if (string.Equals(_draggedLayerTrackId, targetTrackId, StringComparison.Ordinal)) return;
        var move = new TimelineLayerMoveRequestedEventArgs(
            _draggedLayerTrackId,
            targetTrackId,
            _layerDropPlacement,
            ShouldMoveLayerOutOfMaskOnDrag(IsTrackMaskedContent(sourceIndex), _layerDropPlacement));
        // Finish capture before a modal confirmation can cancel or re-enter the drag session.
        EndMouseDrag(canceled: false);
        LayerMoveRequested?.Invoke(this, move);
    }

    internal static bool ShouldMoveLayerOutOfMaskOnDrag(
        bool isMaskedContent,
        TimelineLayerDropPlacement placement) =>
        isMaskedContent && placement != TimelineLayerDropPlacement.Mask;

    private TimelineLayerDropPlacement LayerDropPlacementFor(int trackIndex, int y, TimelineLayout layout)
    {
        var sourceTrack = string.IsNullOrWhiteSpace(_draggedLayerTrackId) ? -1 : TrackIndexForId(_draggedLayerTrackId);
        var sourceKind = GetTrackLayerKind(sourceTrack);
        var targetKind = GetTrackLayerKind(trackIndex);
        var rowTop = layout.RowTop + (VisibleTrackPosition(trackIndex) - _firstVisibleTrack) * _rowHeight;
        var localY = y - rowTop;
        var withinCenter = localY >= _rowHeight / 4 && localY < _rowHeight * 3 / 4;
        if (DrawingScene() is not null
            && withinCenter
            && ((sourceKind == DrawingLayerKind.Mask && targetKind == DrawingLayerKind.Drawing)
                || (sourceKind == DrawingLayerKind.Drawing && targetKind == DrawingLayerKind.Mask)))
        {
            return TimelineLayerDropPlacement.Mask;
        }

        if (GetTrackLayerKind(trackIndex) != DrawingLayerKind.Folder) return localY < _rowHeight / 2
            ? TimelineLayerDropPlacement.Before
            : TimelineLayerDropPlacement.After;

        if (localY >= _rowHeight / 4 && localY < _rowHeight * 3 / 4) return TimelineLayerDropPlacement.Inside;
        return localY < _rowHeight / 2 ? TimelineLayerDropPlacement.Before : TimelineLayerDropPlacement.After;
    }

    private void BeginFrameSelection(int trackIndex, int frame, Keys modifiers)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return;
        var cell = new TimelineFrameCell(_timeline.Tracks[trackIndex].Id, frame);
        CurrentFrame = frame;
        if ((modifiers & Keys.Shift) == Keys.Shift && _selectionAnchor is { } anchor)
        {
            SelectFrameRange(anchor, cell);
            return;
        }

        if ((modifiers & Keys.Control) == Keys.Control)
        {
            if (!_selectedFrameCells.Add(cell)) _selectedFrameCells.Remove(cell);
            _selectionAnchor = cell;
            NotifyFrameSelectionChanged();
            return;
        }

        SetFrameSelection([cell], cell);
    }

    private void UpdateFrameSelection(int trackIndex, int frame)
    {
        if (_selectionAnchor is not { } anchor || trackIndex < 0 || trackIndex >= TrackCount) return;
        var end = new TimelineFrameCell(_timeline.Tracks[trackIndex].Id, frame);
        if (_draggingFrameSelection && _frameSelectionDragEnd == end) return;
        SelectFrameRange(anchor, end);
        if (_draggingFrameSelection)
        {
            _frameSelectionDragEnd = end;
            // Paint both the live range and its playhead before deferred subscribers run.
            if (IsHandleCreated) Update();
        }
    }

    private void HandleFrameSelectionPointerMove(Point location, TimelineLayout layout)
    {
        _frameSelectionPointer = location;
        var wantsAutoScroll = ResolveFrameSelectionVerticalScrollDelta(location.Y, layout.GridBounds) != 0
            || ResolveFrameTransformHorizontalScrollDelta(location.X, layout.GridBounds) != 0;
        if (!wantsAutoScroll)
        {
            _frameSelectionAutoScrollTimer.Stop();
        }
        else if (!_frameSelectionAutoScrollTimer.Enabled)
        {
            _frameSelectionAutoScrollTimer.Start();
        }

        UpdateFrameSelectionFromPointer(location, layout);
    }

    private void TickFrameSelectionAutoScroll()
    {
        var scrolled = _draggingFrameSelection
            ? AutoScrollFrameSelection(_frameSelectionPointer)
            : _draggingFrameTransform && AutoScrollFrameTransform(_frameTransformPointer);
        if (!scrolled)
        {
            _frameSelectionAutoScrollTimer.Stop();
        }
    }

    /// <summary>
    /// Cancels timeline drags that would otherwise keep capturing the mouse and commit into the
    /// document after another command (playback) started.
    /// </summary>
    internal void CancelDragForPlayback()
    {
        _audioRows.CancelDrag();
        _postTracks?.CancelDrag();
        if (!_draggingFrameTransform && !_draggingFrameSelection && !_draggingPlayhead && _draggedLayerTrackId is null)
        {
            return;
        }

        EndMouseDrag(canceled: true);
    }

    internal bool AutoScrollFrameSelection(Point location)
    {
        var layout = CreateLayout();
        var verticalDelta = FrameDragEdgeScrollTracks(location.Y, layout);
        var horizontalDelta = FrameDragEdgeScrollFrames(location.X, layout);
        if (verticalDelta == 0 && horizontalDelta == 0) return false;

        var previousFirstVisibleTrack = _firstVisibleTrack;
        var previousFirstVisibleFrame = _firstVisibleFrame;
        if (verticalDelta != 0) SetFirstVisibleTrack(_firstVisibleTrack + verticalDelta);
        if (horizontalDelta != 0) SetFirstVisibleFrame(_firstVisibleFrame + horizontalDelta);
        if (_firstVisibleTrack == previousFirstVisibleTrack && _firstVisibleFrame == previousFirstVisibleFrame) return false;

        UpdateFrameSelectionFromPointer(location, layout);
        return true;
    }

    internal static int ResolveFrameSelectionVerticalScrollDelta(int pointerY, Rectangle gridBounds)
    {
        if (gridBounds.Height <= 0) return 0;
        if (pointerY < gridBounds.Top) return -1;
        return pointerY >= gridBounds.Bottom ? 1 : 0;
    }

    /// <summary>
    /// Converts how far the pointer sits outside the grid during a frame drag into a track step.
    /// The step grows with the overshoot so a long vertical drag is not limited to one row per
    /// timer tick, but it stays tightly capped because the timer only fires a few times a second.
    /// </summary>
    private int FrameDragEdgeScrollTracks(int pointerY, TimelineLayout layout)
    {
        var bounds = layout.GridBounds;
        if (bounds.Height <= 0) return 0;
        var overshoot = pointerY < bounds.Top
            ? bounds.Top - pointerY
            : pointerY >= bounds.Bottom ? pointerY - bounds.Bottom + 1 : 0;
        if (overshoot <= 0) return 0;
        var step = Math.Clamp(1 + overshoot / Math.Max(1, _rowHeight), 1, MaximumFrameDragScrollTracks);
        return pointerY < bounds.Top ? -step : step;
    }

    /// <summary>Frame-count counterpart of <see cref="FrameDragEdgeScrollTracks"/>.</summary>
    private int FrameDragEdgeScrollFrames(int pointerX, TimelineLayout layout)
    {
        var bounds = layout.GridBounds;
        if (bounds.Width <= 0) return 0;
        var overshoot = pointerX < bounds.Left
            ? bounds.Left - pointerX
            : pointerX >= bounds.Right ? pointerX - bounds.Right + 1 : 0;
        if (overshoot <= 0) return 0;
        var step = Math.Clamp(1 + overshoot / Math.Max(1, _frameCellWidth), 1, MaximumFrameDragScrollFrames);
        return pointerX < bounds.Left ? -step : step;
    }

    internal void UpdateFrameSelectionFromPointer(Point location)
    {
        UpdateFrameSelectionFromPointer(location, CreateLayout());
    }

    private void UpdateFrameSelectionFromPointer(Point location, TimelineLayout layout)
    {
        var visibleTracks = VisibleTrackIndices();
        if (visibleTracks.Count == 0) return;

        var firstVisiblePosition = Math.Clamp(_firstVisibleTrack, 0, visibleTracks.Count - 1);
        var visibleTrackCount = Math.Min(
            VisibleTrackCapacity(layout),
            visibleTracks.Count - firstVisiblePosition);
        var (trackOffset, frameColumn) = ResolveFrameSelectionDragOffset(
            location,
            layout.GridBounds,
            _rowHeight,
            _frameCellWidth,
            visibleTrackCount);
        if (trackOffset < 0 || frameColumn < 0) return;

        var trackIndex = visibleTracks[firstVisiblePosition + trackOffset];
        var frame = (int)Math.Min(
            MaximumSelectableFrame(layout),
            (long)_firstVisibleFrame + frameColumn);
        UpdateFrameSelection(trackIndex, Math.Max(StartFrame, frame));
    }

    internal static (int TrackOffset, int FrameColumn) ResolveFrameSelectionDragOffset(
        Point location,
        Rectangle gridBounds,
        int rowHeight,
        int frameCellWidth,
        int visibleTrackCount)
    {
        if (gridBounds.Width <= 0
            || gridBounds.Height <= 0
            || rowHeight <= 0
            || frameCellWidth <= 0
            || visibleTrackCount <= 0)
        {
            return (-1, -1);
        }

        var x = Math.Clamp(location.X, gridBounds.Left, gridBounds.Right - 1);
        var y = Math.Clamp(location.Y, gridBounds.Top, gridBounds.Bottom - 1);
        var trackOffset = Math.Min((y - gridBounds.Top) / rowHeight, visibleTrackCount - 1);
        var frameColumn = (x - gridBounds.Left) / frameCellWidth;
        return (trackOffset, frameColumn);
    }

    private void SelectFrameRange(TimelineFrameCell anchor, TimelineFrameCell end)
    {
        var anchorTrack = TrackIndexForId(anchor.TrackId);
        var endTrack = TrackIndexForId(end.TrackId);
        if (anchorTrack < 0 || endTrack < 0) return;

        var visibleTracks = VisibleTrackIndices();
        var anchorPosition = VisibleTrackPosition(anchorTrack);
        var endPosition = VisibleTrackPosition(endTrack);
        if (anchorPosition < 0 || endPosition < 0) return;
        var firstTrack = Math.Min(anchorPosition, endPosition);
        var lastTrack = Math.Max(anchorPosition, endPosition);
        var firstFrame = Math.Max(StartFrame, Math.Min(anchor.Frame, end.Frame));
        var lastFrame = Math.Max(anchor.Frame, end.Frame);
        if (firstFrame > lastFrame) return;
        var cells = new HashSet<TimelineFrameCell>((lastTrack - firstTrack + 1) * (lastFrame - firstFrame + 1));
        for (var trackPosition = firstTrack; trackPosition <= lastTrack; trackPosition++)
        {
            var trackId = _timeline.Tracks[visibleTracks[trackPosition]].Id;
            for (var frame = firstFrame; frame <= lastFrame; frame++)
            {
                cells.Add(new TimelineFrameCell(trackId, frame));
            }
        }

        ApplyFrameSelection(cells, anchor);
        CurrentFrame = end.Frame;
    }

    private void SetFrameSelection(IEnumerable<TimelineFrameCell> cells, TimelineFrameCell? anchor)
    {
        var nextSelection = new HashSet<TimelineFrameCell>();
        foreach (var cell in cells)
        {
            if (TrackIndexForId(cell.TrackId) < 0 || cell.Frame < StartFrame) continue;
            nextSelection.Add(cell);
        }

        ApplyFrameSelection(nextSelection, anchor);
    }

    private void ApplyFrameSelection(HashSet<TimelineFrameCell> nextSelection, TimelineFrameCell? anchor)
    {
        var selectionChanged = !_selectedFrameCells.SetEquals(nextSelection);
        var anchorChanged = _selectionAnchor != anchor;
        if (!selectionChanged && !anchorChanged) return;

        if (_draggingFrameSelection && selectionChanged) InvalidateFrameSelectionTransformBounds(CreateLayout());
        _selectedFrameCells = nextSelection;
        _selectionAnchor = anchor;
        NotifyFrameSelectionChanged(selectionChanged);
    }

    private IReadOnlyList<TimelineFrameCell> CommandCells()
    {
        var selected = SelectedCells();
        if (selected.Count > 0) return selected;
        var activeTrack = GetActiveTrackIndex();
        return !IsTrackEditableInCurrentPresentation(activeTrack)
            ? []
            : [new TimelineFrameCell(_timeline.Tracks[activeTrack].Id, CurrentFrame)];
    }

    private IReadOnlyList<TimelineFrameCell> SelectedCells()
    {
        return _selectedFrameCells
            .Where(cell =>
            {
                var trackIndex = TrackIndexForId(cell.TrackId);
                return IsTrackEditableInCurrentPresentation(trackIndex)
                    && VisibleTrackPosition(trackIndex) >= 0
                    && cell.Frame >= StartFrame;
            })
            .OrderBy(cell => TrackIndexForId(cell.TrackId))
            .ThenBy(cell => cell.Frame)
            .ToArray();
    }

    internal static bool CanReverseFrameSelection(IEnumerable<TimelineFrameCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        return cells
            .GroupBy(cell => cell.TrackId, StringComparer.Ordinal)
            .Any(group => group.Select(cell => cell.Frame).Distinct().Count() > 1);
    }

    internal static TimelineTweenSelection? ResolveSingleTweenSelection(
        AnimationTimeline timeline,
        IReadOnlyList<TimelineFrameCell> cells,
        bool includeDisplayTweens = false)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        if (cells.Count == 0) return null;

        TimelineTweenSelection? resolved = null;
        foreach (var cell in cells)
        {
            var tween = timeline.EvaluateTween(cell.TrackId, cell.Frame);
            if (includeDisplayTweens && tween is null)
            {
                tween = timeline.FindTrack(cell.TrackId)?.EvaluateInterruptedTween(cell.Frame);
            }
            if (tween is not { } span) return null;
            var candidate = new TimelineTweenSelection(cell.TrackId, span.StartFrame, span.EndFrame);
            if (resolved is { } current && current != candidate) return null;
            resolved = candidate;
        }

        return resolved;
    }

    private TimelineTweenSelection? ResolveLiveTweenSelection(TimelineTweenSelection? candidate)
    {
        if (candidate is not { } selection) return null;
        var track = _timeline?.FindTrack(selection.TrackId);
        return track?.Tweens.Any(tween =>
            tween.StartFrame == selection.StartFrame && tween.EndFrame == selection.EndFrame) == true
                ? selection
                : null;
    }

    private void UpdateSelectedTweenFromFrameSelection(bool forceNotification = false)
    {
        var next = ResolveSingleTweenSelection(_timeline, SelectedCells());
        if (_selectedTween == next && !forceNotification) return;
        _selectedTween = next;
        Invalidate();
        SelectedTweenChanged?.Invoke(this, EventArgs.Empty);
    }

    private int TrackIndexForId(string trackId)
    {
        if (string.IsNullOrWhiteSpace(trackId)) return -1;
        EnsureTimelineStructureCache();
        return _trackIndicesByIdCache.GetValueOrDefault(trackId, -1);
    }

    private void NotifyFrameSelectionChanged(bool visualStateChanged = true)
    {
        ResetFrameSelectionGeometry();
        if (!_draggingFrameSelection) UpdateSelectedTweenFromFrameSelection();
        if (visualStateChanged)
        {
            if (_draggingFrameSelection) InvalidateFrameSelectionTransformBounds(CreateLayout());
            else Invalidate();
        }
        if (_draggingFrameSelection)
        {
            _frameSelectionNotificationPending = true;
            return;
        }
        FrameSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private IReadOnlyList<int> SelectedLayerTrackIndices()
    {
        return VisibleTrackIndices()
            .Where(trackIndex => (_shotFilterActive
                    ? IsTrackSelectableRow(trackIndex)
                    : IsTrackLayer(trackIndex))
                && IsTrackSelected(trackIndex))
            .ToArray();
    }

    private bool IsTrackSelected(int trackIndex)
    {
        return trackIndex >= 0
            && trackIndex < TrackCount
            && _selectedLayerTrackIds.Contains(_timeline.Tracks[trackIndex].Id);
    }

    private void SelectLayerTrack(int trackIndex, Keys modifiers)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return;
        if (!IsTrackSelectableRow(trackIndex))
        {
            SetActiveTrack(trackIndex);
            return;
        }

        var trackId = _timeline.Tracks[trackIndex].Id;
        var previousSelection = new HashSet<string>(_selectedLayerTrackIds, StringComparer.Ordinal);
        var layout = CreateLayout();
        var visibleTracks = VisibleTrackIndices();
        var control = (modifiers & Keys.Control) == Keys.Control;
        var shift = (modifiers & Keys.Shift) == Keys.Shift;
        if (shift
            && !string.IsNullOrWhiteSpace(_layerSelectionAnchorTrackId)
            && TrackIndexForId(_layerSelectionAnchorTrackId) is var anchorTrack
            && anchorTrack >= 0
            && visibleTracks.IndexOf(anchorTrack) is var anchorPosition
            && anchorPosition >= 0
            && visibleTracks.IndexOf(trackIndex) is var trackPosition
            && trackPosition >= 0)
        {
            _selectedLayerTrackIds.Clear();
            var first = Math.Min(anchorPosition, trackPosition);
            var last = Math.Max(anchorPosition, trackPosition);
            for (var position = first; position <= last; position++)
            {
                var candidate = visibleTracks[position];
                if (IsTrackSelectableRow(candidate)) _selectedLayerTrackIds.Add(_timeline.Tracks[candidate].Id);
            }
        }
        else if (control)
        {
            if (!_selectedLayerTrackIds.Remove(trackId))
            {
                _selectedLayerTrackIds.Add(trackId);
                _layerSelectionAnchorTrackId = trackId;
            }
            else if (string.Equals(_layerSelectionAnchorTrackId, trackId, StringComparison.Ordinal))
            {
                _layerSelectionAnchorTrackId = null;
            }
        }
        else
        {
            _selectedLayerTrackIds.Clear();
            _selectedLayerTrackIds.Add(trackId);
            _layerSelectionAnchorTrackId = trackId;
        }

        SetActiveTrack(trackIndex);
        if (shift) Invalidate();
        else InvalidateLayerSelectionChanges(layout, previousSelection);
    }

    private void InvalidateLayerSelectionChanges(TimelineLayout layout, IReadOnlySet<string> previousSelection)
    {
        foreach (var trackId in previousSelection)
        {
            if (_selectedLayerTrackIds.Contains(trackId)) continue;
            InvalidateTrackRow(layout, TrackIndexForId(trackId));
        }

        foreach (var trackId in _selectedLayerTrackIds)
        {
            if (previousSelection.Contains(trackId)) continue;
            InvalidateTrackRow(layout, TrackIndexForId(trackId));
        }
    }

    private void PrepareLayerTrackAction(int trackIndex)
    {
        if (!IsTrackSelected(trackIndex)) SelectLayerTrack(trackIndex, Keys.None);
        else SetActiveTrack(trackIndex);
    }

    internal void SelectAllVisibleLayerTracks()
    {
        _selectedLayerTrackIds.Clear();
        foreach (var trackIndex in VisibleTrackIndices())
        {
            if (_shotFilterActive
                ? IsTrackSelectableRow(trackIndex)
                : IsTrackLayer(trackIndex))
            {
                _selectedLayerTrackIds.Add(_timeline.Tracks[trackIndex].Id);
            }
        }

        var active = GetActiveTrackIndex();
        _layerSelectionAnchorTrackId = IsTrackSelected(active)
            ? _timeline.Tracks[active].Id
            : _selectedLayerTrackIds.FirstOrDefault();
        Invalidate();
    }

    private void PruneLayerSelection()
    {
        _selectedLayerTrackIds.RemoveWhere(trackId =>
        {
            var trackIndex = TrackIndexForId(trackId);
            return trackIndex < 0
                || !IsTrackSelectableRow(trackIndex)
                || VisibleTrackPosition(trackIndex) < 0;
        });
        if (!string.IsNullOrWhiteSpace(_layerSelectionAnchorTrackId)
            && !_selectedLayerTrackIds.Contains(_layerSelectionAnchorTrackId))
        {
            _layerSelectionAnchorTrackId = null;
        }
    }

    private void SetActiveTrack(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return;
        var previousVisibleTrackCount = VisibleTrackCount();
        ExpandAncestorsForTrack(trackIndex);
        var visibleTrackStructureChanged = previousVisibleTrackCount != VisibleTrackCount();
        var layout = CreateLayout();
        var previousTrackIndex = GetActiveTrackIndex();
        var previousTrackId = ActiveTrackId;
        var track = _timeline.Tracks[trackIndex];
        _activeTrackId = track.Id;
        LayoutHeaderControls(layout, IsOnionSkinControlsAvailable());

        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            var layerIndex = GetTrackLayerIndex(trackIndex);
            if (layerIndex >= 0) drawingScene.ActiveLayer = layerIndex;
        }
        else if (_sceneDefinition is not null && !IsSceneShotTrack(trackIndex))
        {
            _sceneDefinition.SetActiveLayer(track.TargetId);
        }

        var previousFirstVisibleTrack = _firstVisibleTrack;
        EnsureActiveTrackVisible();
        if (visibleTrackStructureChanged || previousFirstVisibleTrack != _firstVisibleTrack)
        {
            Invalidate();
        }
        else
        {
            InvalidateTrackRow(layout, previousTrackIndex);
            InvalidateTrackRow(layout, trackIndex);
        }
        if (!string.Equals(previousTrackId, track.Id, StringComparison.Ordinal))
        {
            if (!_suppressActiveLayerChanged) ActiveLayerChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private int GetActiveTrackIndex()
    {
        if (TrackCount == 0) return -1;

        var rememberedIndex = TrackIndexForId(_activeTrackId ?? "");

        if (rememberedIndex >= 0
            && (_drawingObjectDefinition?.Instances.Any(instance => string.Equals(
                    instance.Id,
                    _timeline.Tracks[rememberedIndex].TargetId,
                    StringComparison.Ordinal)) == true
                || IsSceneLightTrack(rememberedIndex)
                || IsSceneShotTrack(rememberedIndex)))
        {
            return IsTrackActiveInCurrentTabGroup(rememberedIndex) ? rememberedIndex : -1;
        }

        var modelIndex = GetModelActiveTrackIndex();
        if (modelIndex >= 0) return IsTrackActiveInCurrentTabGroup(modelIndex) ? modelIndex : -1;

        return rememberedIndex >= 0 && IsTrackActiveInCurrentTabGroup(rememberedIndex) ? rememberedIndex : -1;
    }

    private int GetModelActiveTrackIndex()
    {
        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            if (drawingScene.ActiveLayer < 0 || drawingScene.ActiveLayer >= drawingScene.LayerIds.Length) return -1;

            return TrackIndexForTarget(drawingScene.LayerIds[drawingScene.ActiveLayer]);
        }

        return _sceneDefinition is null ? -1 : TrackIndexForTarget(_sceneDefinition.ActiveLayerId);
    }

    private int TrackIndexForTarget(string targetId) =>
        !string.IsNullOrEmpty(targetId) && _timeline.FindTrackByTargetId(targetId) is { } track
            ? TrackIndexForId(track.Id) : -1;

    private string GetTrackName(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return UiLocalization.T("Track");
        var targetId = _timeline.Tracks[trackIndex].TargetId;
        if (_context is SceneBlockChunkTimeline chunk) return chunk.LayerName(targetId);

        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            var layerIndex = GetTrackLayerIndex(trackIndex);
            if (layerIndex >= 0) return drawingScene.LayerNames[layerIndex];
        }

        if (_drawingObjectDefinition is not null)
        {
            var instance = _drawingObjectDefinition.Instances.FirstOrDefault(item => string.Equals(item.Id, targetId, StringComparison.Ordinal));
            if (instance is not null) return instance.Name;
        }

        if (_sceneDefinition is not null)
        {
            var layer = _sceneDefinition.FindLayer(targetId);
            if (layer is not null) return layer.Name;
            var light = _sceneDefinition.FindLight(targetId);
            if (light is not null) return light.Name;
            var shot = _sceneDefinition.FindShot(targetId);
            if (shot is not null) return shot.Name;
        }

        return string.Format(UiLocalization.T("Track {0}"), trackIndex + 1);
    }

    private int GetTrackLayerIndex(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return -1;
        EnsureTimelineStructureCache();
        return trackIndex < _trackLayerIndicesCache.Length ? _trackLayerIndicesCache[trackIndex] : -1;
    }

    private DrawingLayerKind GetTrackLayerKind(int trackIndex)
    {
        var drawingScene = LayerHierarchyScene();
        var layer = GetTrackLayerIndex(trackIndex);
        if (drawingScene is not null && layer >= 0) return drawingScene.GetLayerKind(layer);
        if (_sceneDefinition is not null && trackIndex >= 0 && trackIndex < TrackCount
            && _sceneDefinition.FindLayer(_timeline.Tracks[trackIndex].TargetId) is { } sceneLayer)
            return sceneLayer.Kind.ToDrawingLayerKind();
        return DrawingLayerKind.Drawing;
    }

    private bool IsTrackMaskedContent(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return false;
        var targetId = _timeline.Tracks[trackIndex].TargetId;
        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            var layer = GetTrackLayerIndex(trackIndex);
            return layer >= 0 && drawingScene.TryGetMaskLayerIndex(layer, out _);
        }

        if (_sceneDefinition?.FindLayer(targetId) is not { Kind: SceneLayerKind.Content } contentLayer
            || string.IsNullOrWhiteSpace(contentLayer.MaskLayerId))
        {
            return false;
        }

        return _sceneDefinition.FindLayer(contentLayer.MaskLayerId)?.Kind == SceneLayerKind.Mask;
    }

    private int GetTrackDisplayDepth(int trackIndex)
    {
        var layer = GetTrackLayerIndex(trackIndex);
        return (uint)layer < (uint)_layerDisplayDepthsCache.Length ? _layerDisplayDepthsCache[layer] : 0;
    }

    private int GetTrackLabelLeft(int trackIndex)
    {
        return DockContentBounds.Left + (_shotFilterActive ? ScaleTimelineMetric(30)
            : ScaleTimelineMetric(23 + GetTrackDisplayDepth(trackIndex) * 12));
    }

    private List<int> VisibleTrackIndices()
    {
        EnsureTimelineStructureCache();
        return _visibleTrackIndicesCache;
    }

    private void EnsureTimelineStructureCache()
    {
        if (!_timelineStructureCacheDirty) return;
        _timelineStructureCacheDirty = false;
        _visibleTrackIndicesCache.Clear();
        _trackIndicesByIdCache.Clear();
        _visibleTrackPositionsCache = new int[TrackCount];
        _trackLayerIndicesCache = new int[TrackCount];
        Array.Fill(_visibleTrackPositionsCache, -1);
        Array.Fill(_trackLayerIndicesCache, -1);

        for (var trackIndex = 0; trackIndex < TrackCount; trackIndex++)
        {
            _trackIndicesByIdCache.TryAdd(_timeline.Tracks[trackIndex].Id, trackIndex);
        }

        var drawingScene = LayerHierarchyScene();
        if (drawingScene is null || _shotFilterActive)
        {
            _layerDisplayDepthsCache = [];
            _layerHasMaskContentCache = [];
            for (var trackIndex = 0; trackIndex < TrackCount; trackIndex++)
            {
                if ((_shotFilterActive || IsTrackInActiveTabGroup(trackIndex))
                    && IsTrackVisibleInActiveShot(trackIndex))
                {
                    _visibleTrackIndicesCache.Add(trackIndex);
                }
            }

            UpdateVisibleTrackPositions();
            return;
        }

        var hierarchy = drawingScene.BuildLayerHierarchy(HierarchyMaskIds(drawingScene));
        _layerDisplayDepthsCache = new int[drawingScene.LayerCount];
        _layerHasMaskContentCache = new bool[drawingScene.LayerCount];
        var trackIndexByLayer = new int[drawingScene.LayerCount];
        var inContext = new bool[drawingScene.LayerCount];
        for (var layer = 0; layer < drawingScene.LayerCount; layer++)
        {
            var trackIndex = TrackIndexForTarget(drawingScene.LayerIds[layer]);
            trackIndexByLayer[layer] = trackIndex;
            if (trackIndex < 0) continue;
            _trackLayerIndicesCache[trackIndex] = layer;
            if (!IsTrackInActiveTabGroup(trackIndex) || !IsTrackVisibleInActiveShot(trackIndex)) continue;
            inContext[layer] = true;
            for (var parent = hierarchy.FolderParentOf(layer); parent >= 0 && !inContext[parent];
                parent = hierarchy.FolderParentOf(parent))
            {
                inContext[parent] = true;
            }

            var mask = hierarchy.MaskOf(layer);
            if (mask >= 0) inContext[mask] = true;
        }

        var hiddenByFolder = new bool[drawingScene.LayerCount];
        // Parents precede their children, including masked rows. Resolve indentation
        // once here for both painting and pointer hit tests, even for collapsed rows.
        foreach (var layer in hierarchy.DisplayOrder)
        {
            var parent = hierarchy.FolderParentOf(layer);
            hiddenByFolder[layer] = parent >= 0
                && (hiddenByFolder[parent] || _collapsedFolderLayerIds.Contains(drawingScene.LayerIds[parent]));
            var mask = hierarchy.MaskOf(layer);
            var depth = parent < 0 ? 0 : _layerDisplayDepthsCache[parent] + 1;
            if (mask >= 0)
            {
                depth = Math.Max(depth, _layerDisplayDepthsCache[mask] + 1);
                _layerHasMaskContentCache[mask] = true;
            }
            _layerDisplayDepthsCache[layer] = depth;
            var trackIndex = trackIndexByLayer[layer];
            if (trackIndex < 0 || !inContext[layer] || hiddenByFolder[layer]
                || mask >= 0 && _collapsedMaskLayerIds.Contains(drawingScene.LayerIds[mask]))
            {
                continue;
            }

            _visibleTrackIndicesCache.Add(trackIndex);
        }

        for (var trackIndex = 0; trackIndex < TrackCount; trackIndex++)
        {
            var layer = _trackLayerIndicesCache[trackIndex];
            if (layer < 0
                && IsTrackInActiveTabGroup(trackIndex)
                && IsTrackVisibleInActiveShot(trackIndex))
            {
                _visibleTrackIndicesCache.Add(trackIndex);
            }
        }
        UpdateVisibleTrackPositions();
    }

    private void UpdateVisibleTrackPositions()
    {
        if (!_shotFilterActive && _timeline.TabGroupOrderingEnabled
            && _timeline.ActiveTabGroupId == AnimationTimeline.AllTabGroupId)
        {
            var ordered = _visibleTrackIndicesCache.OrderByDescending(index =>
                _timeline.TabGroupOrdinal(_timeline.Tracks[index].TabGroupId)).ToArray();
            _visibleTrackIndicesCache.Clear();
            _visibleTrackIndicesCache.AddRange(ordered);
        }
        if (_sceneDefinition is not null)
        {
            var ordered = _visibleTrackIndicesCache.OrderByDescending(IsSceneShotTrack).ToArray();
            _visibleTrackIndicesCache.Clear();
            _visibleTrackIndicesCache.AddRange(ordered);
        }
        ApplyAllTabGroupCollapse();
        for (var position = 0; position < _visibleTrackIndicesCache.Count; position++)
        {
            _visibleTrackPositionsCache[_visibleTrackIndicesCache[position]] = position;
        }
    }

    private void InvalidateTimelineStructureCache()
    {
        _timelineStructureCacheDirty = true;
        ResetFrameSelectionGeometry();
    }

    private int VisibleTrackCount() => VisibleTrackIndices().Count;

    private int VisibleTrackPosition(int trackIndex)
    {
        if (trackIndex < 0) return -1;
        EnsureTimelineStructureCache();
        return trackIndex < _visibleTrackPositionsCache.Length ? _visibleTrackPositionsCache[trackIndex] : -1;
    }

    private bool IsLayerHiddenByCollapsedGroup(VectorScene drawingScene, int layer)
    {
        var parent = drawingScene.GetLayerParentIndex(layer);
        for (var depth = 0; parent >= 0 && depth < drawingScene.LayerCount; depth++)
        {
            if (_collapsedFolderLayerIds.Contains(drawingScene.LayerIds[parent])) return true;
            parent = drawingScene.GetLayerParentIndex(parent);
        }

        return _collapsedMaskLayerIds.Contains(HierarchyMaskId(drawingScene, layer));
    }

    private bool IsTrackFolder(int trackIndex) => GetTrackLayerKind(trackIndex) == DrawingLayerKind.Folder;

    private bool IsTrackMaskGroup(int trackIndex)
    {
        var layer = GetTrackLayerIndex(trackIndex);
        return (uint)layer < (uint)_layerHasMaskContentCache.Length && _layerHasMaskContentCache[layer];
    }

    private bool IsTrackCollapsible(int trackIndex) => IsTrackFolder(trackIndex) || IsTrackMaskGroup(trackIndex);

    private bool IsTrackCollapsed(int trackIndex)
    {
        var drawingScene = LayerHierarchyScene();
        var layer = GetTrackLayerIndex(trackIndex);
        if (drawingScene is null || layer < 0) return false;

        return drawingScene.GetLayerKind(layer) switch
        {
            DrawingLayerKind.Folder => _collapsedFolderLayerIds.Contains(drawingScene.LayerIds[layer]),
            DrawingLayerKind.Mask => _collapsedMaskLayerIds.Contains(drawingScene.LayerIds[layer]),
            _ => false
        };
    }

    private bool ExpandAncestorsForTrack(int trackIndex)
    {
        var expandedTabGroup = UsesAllTabGroupCollapse && trackIndex >= 0 && trackIndex < TrackCount
            && VisibleTrackPosition(trackIndex) < 0
            && _collapsedTabGroupTrackIds.Remove(_timeline.Tracks[trackIndex].TabGroupId);
        if (expandedTabGroup) InvalidateTimelineStructureCache();
        var drawingScene = LayerHierarchyScene();
        var layer = GetTrackLayerIndex(trackIndex);
        if (drawingScene is null || layer < 0) return expandedTabGroup;
        var changed = expandedTabGroup;
        var parent = drawingScene.GetLayerParentIndex(layer);
        var visited = new HashSet<int>();
        while (parent >= 0 && visited.Add(parent))
        {
            changed |= _collapsedFolderLayerIds.Remove(drawingScene.LayerIds[parent]);
            parent = drawingScene.GetLayerParentIndex(parent);
        }

        changed |= _collapsedMaskLayerIds.Remove(HierarchyMaskId(drawingScene, layer));

        if (changed) InvalidateTimelineStructureCache();
        return changed;
    }

    private void ToggleActiveTrackGroupCollapsed()
    {
        var trackIndex = GetActiveTrackIndex();
        if (trackIndex >= 0) ToggleTrackGroupCollapsed(trackIndex);
    }

    private bool ToggleTrackGroupCollapsedFromKeyboard(bool collapse)
    {
        var trackIndex = GetActiveTrackIndex();
        if (IsCollapsedTabGroupRow(trackIndex))
        {
            if (collapse) return false;
            ToggleAllTabGroupCollapsed();
            return true;
        }
        if (!IsTrackCollapsible(trackIndex)) return false;
        if (collapse == IsTrackCollapsed(trackIndex)) return false;
        ToggleTrackGroupCollapsed(trackIndex);
        return true;
    }

    private void ToggleTrackGroupCollapsed(int trackIndex)
    {
        var drawingScene = LayerHierarchyScene();
        var layer = GetTrackLayerIndex(trackIndex);
        if (drawingScene is null || layer < 0 || !IsTrackCollapsible(trackIndex)) return;

        var collapsedLayerIds = drawingScene.GetLayerKind(layer) == DrawingLayerKind.Folder
            ? _collapsedFolderLayerIds
            : _collapsedMaskLayerIds;
        var layerId = drawingScene.LayerIds[layer];
        if (!collapsedLayerIds.Remove(layerId))
        {
            collapsedLayerIds.Add(layerId);
            InvalidateTimelineStructureCache();
            var activeTrack = GetActiveTrackIndex();
            var activeLayer = GetTrackLayerIndex(activeTrack);
            if (activeLayer >= 0 && IsLayerHiddenByCollapsedGroup(drawingScene, activeLayer)) SetActiveTrack(trackIndex);
        }
        else
        {
            InvalidateTimelineStructureCache();
        }

        RemoveCollapsedFrameSelection();
        PruneLayerSelection();
        SetFirstVisibleTrack(_firstVisibleTrack, invalidate: false);
        EnsureActiveTrackVisible();
        _knownLayerVisuals = CaptureLayerVisualSnapshots();
        Invalidate();
    }

    private void PruneCollapsedLayerGroupIds()
    {
        var drawingScene = LayerHierarchyScene();
        if (drawingScene is null)
        {
            var changed = _collapsedFolderLayerIds.Count > 0 || _collapsedMaskLayerIds.Count > 0;
            _collapsedFolderLayerIds.Clear();
            _collapsedMaskLayerIds.Clear();
            if (changed) InvalidateTimelineStructureCache();
            return;
        }

        var removed = _collapsedFolderLayerIds.RemoveWhere(id =>
        {
            var layer = Array.IndexOf(drawingScene.LayerIds, id);
            return layer < 0 || drawingScene.GetLayerKind(layer) != DrawingLayerKind.Folder;
        });
        removed += _collapsedMaskLayerIds.RemoveWhere(id =>
        {
            var layer = Array.IndexOf(drawingScene.LayerIds, id);
            return layer < 0
                || drawingScene.GetLayerKind(layer) != DrawingLayerKind.Mask
                || (_sceneDefinition is not null ? _sceneDefinition.GetMaskContentLayer(id) is null
                    : drawingScene.GetMaskContentLayerIndex(layer) < 0);
        });
        if (removed > 0) InvalidateTimelineStructureCache();
        RemoveCollapsedFrameSelection();
        PruneLayerSelection();
    }

    private void RemoveCollapsedFrameSelection()
    {
        var changed = _selectedFrameCells.RemoveWhere(cell => VisibleTrackPosition(TrackIndexForId(cell.TrackId)) < 0) > 0;
        if (_selectionAnchor is { } anchor && !_selectedFrameCells.Contains(anchor)) _selectionAnchor = null;
        if (changed)
        {
            ResetFrameSelectionGeometry();
            FrameSelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool IsLayerGroupDisclosureHit(int trackIndex, Point point, TimelineLayout layout)
    {
        var rowTop = layout.RowTop + (VisibleTrackPosition(trackIndex) - _firstVisibleTrack) * _rowHeight;
        if ((IsCollapsedTabGroupRow(trackIndex) || IsTrackCollapsible(trackIndex))
            && LayerGroupDisclosureBounds(trackIndex, rowTop).Contains(point)) return true;

        return IsTrackFolder(trackIndex)
            && (ModifierKeys & (Keys.Control | Keys.Shift)) == Keys.None
            && LayerKindGlyphBounds(GetTrackLabelLeft(trackIndex), rowTop + _rowHeight / 2).Contains(point);
    }

    private Rectangle LayerGroupDisclosureBounds(int trackIndex, int rowTop)
    {
        var labelLeft = GetTrackLabelLeft(trackIndex);
        return new Rectangle(labelLeft - 13, rowTop + (_rowHeight - 14) / 2, 12, 14);
    }

    private static void DrawLayerGroupDisclosure(Graphics graphics, Rectangle bounds, bool collapsed)
    {
        var backgroundColor = Theme.PanelStrong;
        using var background = new SolidBrush(backgroundColor);
        using var outline = new Pen(Theme.ReadableUiColor(backgroundColor, Theme.Border));
        graphics.FillRectangle(background, bounds);
        graphics.DrawRectangle(outline, bounds);
        var points = collapsed
            ? new[]
            {
                new Point(bounds.Left + 4, bounds.Top + 3),
                new Point(bounds.Left + 4, bounds.Bottom - 3),
                new Point(bounds.Right - 3, bounds.Top + bounds.Height / 2)
            }
            : new[]
            {
                new Point(bounds.Left + 3, bounds.Top + 4),
                new Point(bounds.Right - 3, bounds.Top + 4),
                new Point(bounds.Left + bounds.Width / 2, bounds.Bottom - 3)
            };
        using var fill = new SolidBrush(Theme.ReadableUiColor(backgroundColor, Theme.Accent));
        graphics.FillPolygon(fill, points);
    }

    private bool IsTrackLocked(int trackIndex)
    {
        if (IsSceneShotTrack(trackIndex))
            return _sceneDefinition?.FindShot(_timeline.Tracks[trackIndex].TargetId)?.Locked == true;
        if (_context is SceneBlockChunkTimeline chunkEditor && ChunkTrackDepth(trackIndex) is var chunkDepth && chunkDepth >= 0)
            return chunkEditor.IsDepthLocked(chunkDepth);
        var drawingScene = DrawingScene() ?? _sceneDefinition?.DrawingScene;
        var layer = _sceneDefinition is not null && trackIndex >= 0 && trackIndex < _timeline.Tracks.Count
            ? Array.IndexOf(_sceneDefinition.DrawingScene.LayerIds, _timeline.Tracks[trackIndex].TargetId)
            : GetTrackLayerIndex(trackIndex);
        return drawingScene is not null
            && layer >= 0
            && drawingScene.IsLayerEffectivelyLocked(layer);
    }

    private void DrawLayerHierarchyGuide(Graphics graphics, int depth, int y, int labelLeft, Color background)
    {
        if (depth <= 0) return;
        using var guide = new Pen(Theme.ReadableUiColor(background, Theme.Muted), 1f);
        var x = labelLeft - 6;
        graphics.DrawLine(guide, x, y, x, y + _rowHeight / 2);
        graphics.DrawLine(guide, x, y + _rowHeight / 2, x + 5, y + _rowHeight / 2);
    }

    private void DrawLayerSwitches(Graphics graphics, int left, int top, int height, bool visible,
        bool locked, Color background, bool emphasized, Color contrastInk, bool showUnlocked)
    {
        var scale = Math.Min(DeviceDpi / 96f, Math.Min((height - 2) / 16f, (LockColumnWidth - 4) / 16f));
        var normal = Theme.ReadableUiColor(background, emphasized ? Theme.Text : Theme.PanelSecondaryText);
        var muted = Theme.ReadableUiColor(background, Theme.Mix(background, Theme.Text, 0.42f));
        var accent = Theme.ReadableUiColor(background, Theme.AccentLabel);
        if (SystemInformation.HighContrast) normal = muted = accent = contrastInk;

        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TranslateTransform(left + VisibilityColumnWidth / 2f, top + height / 2f);
        graphics.ScaleTransform(scale, scale);
        using var pen = new Pen(visible ? normal : muted, 1.45f)
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        };
        graphics.DrawBezier(pen, -7.5f, 0, -3.5f, -6.6f, 3.5f, -6.6f, 7.5f, 0);
        graphics.DrawBezier(pen, -7.5f, 0, -3.5f, 6.6f, 3.5f, 6.6f, 7.5f, 0);
        if (visible)
            graphics.DrawEllipse(pen, -2, -2, 4, 4);
        else
            graphics.DrawLine(pen, -6, -6, 6, 6);

        if (!locked && !showUnlocked)
        {
            graphics.Restore(state);
            return;
        }

        graphics.TranslateTransform((VisibilityColumnWidth + LockColumnWidth) / (2f * scale), 0);
        pen.Color = locked ? accent : emphasized ? normal : muted;
        using var body = new GraphicsPath();
        body.AddArc(-5.5f, -1, 3, 3, 180, 90);
        body.AddArc(2.5f, -1, 3, 3, 270, 90);
        body.AddArc(2.5f, 3.5f, 3, 3, 0, 90);
        body.AddArc(-5.5f, 3.5f, 3, 3, 90, 90);
        body.CloseFigure();
        graphics.DrawPath(pen, body);
        graphics.DrawLine(pen, -3.25f, -1, -3.25f, -3.5f);
        graphics.DrawArc(pen, -3.25f, -6.75f, 6.5f, 6.5f, 180, locked ? 180 : 165);
        if (locked)
        {
            graphics.DrawLine(pen, 3.25f, -3.5f, 3.25f, -1);
            graphics.DrawLine(pen, 0, 2, 0, 3.5f);
        }
        graphics.Restore(state);
    }

    private void DrawTrackKindGlyph(Graphics graphics, int trackIndex, int x, int centerY, Color background)
    {
        if (IsSceneShotTrack(trackIndex))
        {
            SvgIcons.Draw(
                graphics,
                SvgIconKind.Camera,
                new Rectangle(x - 1, centerY - 7, 14, 14),
                Theme.ReadableUiColor(background, Theme.Mix(Theme.Text, GetTrackColor(trackIndex), 0.6f)));
            return;
        }

        if (_sceneDefinition is not null
            && trackIndex >= 0
            && trackIndex < TrackCount
            && _sceneDefinition.FindLight(_timeline.Tracks[trackIndex].TargetId) is { } light)
        {
            var icon = light.Kind switch
            {
                SceneLightKind.Directional => SvgIconKind.DirectionalLight,
                SceneLightKind.Point => SvgIconKind.PointLight,
                SceneLightKind.Area => SvgIconKind.AreaLight,
                _ => SvgIconKind.AmbientLight
            };
            SvgIcons.Draw(
                graphics,
                icon,
                new Rectangle(x - 1, centerY - 7, 14, 14),
                Theme.ReadableUiColor(background, Theme.Mix(Theme.Text, GetTrackColor(trackIndex), 0.6f)));
            return;
        }

        DrawLayerKindGlyph(graphics, GetTrackLayerKind(trackIndex), x, centerY, background);
    }

    private static Rectangle LayerKindGlyphBounds(int x, int centerY) => new(x, centerY - 5, 11, 9);

    private static void DrawLayerKindGlyph(Graphics graphics, DrawingLayerKind kind, int x, int centerY, Color background)
    {
        var bounds = LayerKindGlyphBounds(x, centerY);
        switch (kind)
        {
            case DrawingLayerKind.Folder:
                using (var fill = new SolidBrush(Color.FromArgb(192, 224, 172, 72)))
                using (var outline = new Pen(Color.FromArgb(228, 248, 202, 112)))
                {
                    graphics.FillRectangle(fill, bounds.X, bounds.Y + 2, bounds.Width, bounds.Height - 2);
                    graphics.FillRectangle(fill, bounds.X + 1, bounds.Y, 5, 3);
                    graphics.DrawRectangle(outline, bounds.X, bounds.Y + 2, bounds.Width - 1, bounds.Height - 3);
                }
                break;
            case DrawingLayerKind.Mask:
                var maskColor = Theme.ReadableUiColor(background, Color.FromArgb(230, 130, 205, 208));
                using (var outline = new Pen(maskColor, 1.2f))
                using (var center = new SolidBrush(maskColor))
                {
                    graphics.DrawEllipse(outline, bounds);
                    graphics.FillEllipse(center, x + 4, centerY - 1, 3, 3);
                }
                break;
            default:
                using (var fill = new SolidBrush(Theme.ReadableUiColor(background, Theme.Text)))
                {
                    graphics.FillRectangle(fill, x + 1, centerY - 4, 9, 8);
                }
                break;
        }
    }

    private bool IsTrackVisible(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return false;
        var targetId = _timeline.Tracks[trackIndex].TargetId;

        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            var layerIndex = GetTrackLayerIndex(trackIndex);
            if (layerIndex >= 0) return drawingScene.IsLayerEffectivelyVisible(layerIndex);
        }

        // Block-chunk rows map to real drawing layers, so the eye state must follow them too, and a
        // depth row also reports the hidden state of its own Z slice.
        if (_context is SceneBlockChunkTimeline chunk && ChunkTrackLayerIndex(trackIndex) is var chunkLayer && chunkLayer >= 0)
        {
            return chunk.Scene.DrawingScene!.IsLayerEffectivelyVisible(chunkLayer)
                && !(ChunkTrackDepth(trackIndex) is var chunkDepth && chunkDepth >= 0 && chunk.IsDepthHidden(chunkDepth));
        }

        if (_drawingObjectDefinition is not null)
        {
            return _drawingObjectDefinition.Instances
                .FirstOrDefault(item => string.Equals(item.Id, targetId, StringComparison.Ordinal))?.Visible == true;
        }

        if (_sceneDefinition is not null)
        {
            if (_sceneDefinition.FindShot(targetId) is { } shot) return !shot.Hidden;
            if (_sceneDefinition.FindLight(targetId) is { } light)
            {
                return _sceneDefinition.TryEvaluateLightSettings(light.Id, _currentFrame, out var settings)
                    && settings.Enabled;
            }
            return _sceneDefinition.IsLayerVisible(targetId);
        }

        return true;
    }

    private Color GetTrackColor(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return Theme.Muted;
        var targetId = _timeline.Tracks[trackIndex].TargetId;
        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            var layerIndex = GetTrackLayerIndex(trackIndex);
            if (layerIndex >= 0) return drawingScene.GetLayerColor(layerIndex);
        }

        if (_sceneDefinition?.FindLayer(targetId) is { } sceneLayer) return Color.FromArgb(sceneLayer.ColorArgb);
        if (_sceneDefinition?.FindLight(targetId) is { } light)
            return Color.FromArgb(
                _sceneDefinition.TryEvaluateLightSettings(light.Id, _currentFrame, out var settings)
                    ? settings.ColorArgb
                    : light.Settings.ColorArgb);
        if (_sceneDefinition?.FindShot(targetId) is { } shot) return Color.FromArgb(shot.ColorArgb);
        return Theme.Muted;
    }

    private bool IsTrackOutlined(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return false;
        var targetId = _timeline.Tracks[trackIndex].TargetId;
        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            var layerIndex = GetTrackLayerIndex(trackIndex);
            return layerIndex >= 0 && drawingScene.IsLayerEffectivelyOutlined(layerIndex);
        }

        var sceneDrawing = _sceneDefinition?.DrawingScene;
        return sceneDrawing is not null && sceneDrawing.IsLayerEffectivelyOutlined(Array.IndexOf(sceneDrawing.LayerIds, targetId));
    }

    private bool IsTrackLayer(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return false;
        var targetId = _timeline.Tracks[trackIndex].TargetId;
        var drawingScene = DrawingScene();
        if (drawingScene is not null) return GetTrackLayerIndex(trackIndex) >= 0;
        // Inside a block-chunk editing context the rows are depths, not scene layers,
        // but each depth still maps to a real drawing layer that can be hidden.
        if (_context is SceneBlockChunkTimeline) return ChunkTrackLayerIndex(trackIndex) >= 0;
        return _sceneDefinition?.FindLayer(targetId) is not null;
    }

    /// <summary>
    /// Resolves a block-chunk depth row (mc-depth-N) to the drawing layer that owns that
    /// depth, so visibility toggles inside a chunk affect the real scene layer.
    /// </summary>
    private int ChunkTrackLayerIndex(int trackIndex)
    {
        if (_context is not SceneBlockChunkTimeline chunk || trackIndex < 0 || trackIndex >= TrackCount)
            return -1;
        if (!chunk.TryGetDepth(_timeline.Tracks[trackIndex].TargetId, out var depth)) return -1;
        var scene = chunk.Scene.DrawingScene;
        if (scene is null || !chunk.Grid.Layers.TryGetValue(depth, out var layerId)) return -1;
        return Array.IndexOf(scene.LayerIds, layerId);
    }

    /// <summary>Resolves a block-chunk row to the Z depth it edits inside that chunk.</summary>
    private int ChunkTrackDepth(int trackIndex)
    {
        if (_context is not SceneBlockChunkTimeline chunk || trackIndex < 0 || trackIndex >= TrackCount) return -1;
        return chunk.TryGetDepth(_timeline.Tracks[trackIndex].TargetId, out var depth) ? depth : -1;
    }

    private bool IsSceneLightTrack(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount || _sceneDefinition is null) return false;
        return _sceneDefinition.FindLight(_timeline.Tracks[trackIndex].TargetId) is not null;
    }

    /// <summary>Shot columns carry the shot's framed viewport and behave like light columns.</summary>
    private bool IsSceneShotTrack(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount || _sceneDefinition is null) return false;
        return _sceneDefinition.FindShot(_timeline.Tracks[trackIndex].TargetId) is not null;
    }

    private bool IsTrackSelectableRow(int trackIndex) =>
        _context is SceneBlockChunkTimeline && trackIndex >= 0 && trackIndex < TrackCount
        || IsTrackLayer(trackIndex) || IsSceneLightTrack(trackIndex) || IsSceneShotTrack(trackIndex);

    private bool IsTrackExplicitlyVisible(int trackIndex)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return false;
        var targetId = _timeline.Tracks[trackIndex].TargetId;
        if (IsSceneShotTrack(trackIndex)) return IsTrackVisible(trackIndex);

        var drawingScene = DrawingScene();
        var layerIndex = drawingScene is null ? -1 : GetTrackLayerIndex(trackIndex);
        if (drawingScene is not null && layerIndex >= 0)
        {
            return drawingScene.LayerVisible[layerIndex];
        }

        if (_context is SceneBlockChunkTimeline chunk && ChunkTrackLayerIndex(trackIndex) is var chunkLayer && chunkLayer >= 0)
        {
            return chunk.Scene.DrawingScene!.LayerVisible[chunkLayer]
                && !(ChunkTrackDepth(trackIndex) is var chunkDepth && chunkDepth >= 0 && chunk.IsDepthHidden(chunkDepth));
        }

        if (_drawingObjectDefinition is not null)
        {
            return _drawingObjectDefinition.Instances
                .FirstOrDefault(item => string.Equals(item.Id, targetId, StringComparison.Ordinal))?.Visible == true;
        }

        if (_sceneDefinition?.FindLight(targetId) is { } light)
            return _sceneDefinition.TryEvaluateLightSettings(light.Id, _currentFrame, out var settings)
                && settings.Enabled;
        return _sceneDefinition?.FindLayer(targetId)?.Visible == true;
    }

    private void SetSelectedTrackVisibility(bool visible)
    {
        var tracks = SelectedLayerTrackIndices();
        var changed = false;
        foreach (var trackIndex in tracks)
        {
            changed |= SetTrackVisibility(trackIndex, visible);
        }

        if (!changed) return;
        Invalidate();
        LayerVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool SetTrackVisibility(int trackIndex, bool visible)
    {
        if (trackIndex < 0 || trackIndex >= TrackCount) return false;
        if (IsSceneShotTrack(trackIndex) || IsSceneLightTrack(trackIndex)) return false;
        var targetId = _timeline.Tracks[trackIndex].TargetId;
        var drawingScene = DrawingScene();
        var layerIndex = drawingScene is null ? -1 : GetTrackLayerIndex(trackIndex);
        if (drawingScene is not null && layerIndex >= 0) return drawingScene.SetLayerVisible(layerIndex, visible);

        if (_context is SceneBlockChunkTimeline chunk
            && ChunkTrackLayerIndex(trackIndex) is var chunkLayer
            && chunkLayer >= 0)
        {
            // A chunk depth row hides its own Z slice instead of the whole 16-deep slab layer.
            if (ChunkTrackDepth(trackIndex) is var chunkDepth && chunkDepth >= 0)
            {
                var drawing = chunk.Scene.DrawingScene!;
                if (visible && !drawing.LayerVisible[chunkLayer]) return drawing.SetLayerVisible(chunkLayer, true);
                // Nothing to do only when the slice already sits in the requested state.
                if (chunk.IsDepthHidden(chunkDepth) == !visible) return false;
                ChunkDepthVisibilityRequested?.Invoke(chunkDepth, visible);
                return true;
            }
            return chunk.Scene.DrawingScene!.SetLayerVisible(chunkLayer, visible);
        }

        if (_drawingObjectDefinition is not null)
        {
            var instance = _drawingObjectDefinition.Instances.FirstOrDefault(item => string.Equals(item.Id, targetId, StringComparison.Ordinal));
            if (instance is null || instance.Visible == visible) return false;
            instance.Visible = visible;
            return true;
        }

        return _sceneDefinition?.SetLayerVisible(targetId, visible) == true;
    }

    private void SoloActiveTrack()
    {
        var trackIndex = GetActiveTrackIndex();
        if (trackIndex < 0
            || trackIndex >= TrackCount
            || IsSceneLightTrack(trackIndex)
            || IsSceneShotTrack(trackIndex))
        {
            return;
        }

        _soloVisibilityRequested = true;
        var targetId = _timeline.Tracks[trackIndex].TargetId;

        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            drawingScene.SoloLayer(GetTrackLayerIndex(trackIndex));
            if (_drawingObjectDefinition is not null)
            {
                foreach (var instance in _drawingObjectDefinition.Instances)
                {
                    instance.Visible = string.Equals(instance.Id, targetId, StringComparison.Ordinal);
                }
            }
        }
        else if (_sceneDefinition is not null)
        {
            _sceneDefinition.SoloLayer(targetId);
        }

        Invalidate();
        LayerVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowAllTracks()
    {
        _soloVisibilityRequested = false;
        var drawingScene = DrawingScene();
        if (drawingScene is not null)
        {
            drawingScene.ShowAllLayers();
            if (_drawingObjectDefinition is not null)
            {
                foreach (var instance in _drawingObjectDefinition.Instances) instance.Visible = true;
            }
        }
        else if (_sceneDefinition is not null)
        {
            _sceneDefinition.ShowAllLayers();
        }

        Invalidate();
        LayerVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Forwards the header's unlock-selected request. The workbench owns layer locking, undo and the
    /// scene/drawing-specific rebuilds, so this control only reports the click.
    /// </summary>
    private void SoloUnlockSelectedTracks()
    {
        if (SelectedLayerTrackIndices().Count == 0 && string.IsNullOrWhiteSpace(_activeTrackId)) return;
        SoloUnlockRequested?.Invoke(this, EventArgs.Empty);
    }

    private VectorScene? DrawingScene() => _vectorScene ?? _drawingObjectDefinition?.Scene;

    private VectorScene? LayerHierarchyScene() => DrawingScene()
        ?? (_sceneDefinition is { } scene && (scene.HasLayerFolders || scene.DrawingScene.LayerKinds.Contains(DrawingLayerKind.Mask))
            ? scene.DrawingScene : null);

    private string HierarchyMaskId(VectorScene drawing, int layer) =>
        _sceneDefinition?.FindLayer(drawing.LayerIds[layer])?.MaskLayerId ?? drawing.LayerMaskIds[layer];

    private string[] HierarchyMaskIds(VectorScene drawing)
    {
        if (_sceneDefinition is null) return drawing.LayerMaskIds;
        var links = _sceneDefinition.Layers.Where(layer => layer.MaskLayerId.Length > 0)
            .ToDictionary(layer => layer.Id, layer => layer.MaskLayerId, StringComparer.Ordinal);
        return drawing.LayerIds.Select(id => links.GetValueOrDefault(id, "")).ToArray();
    }

    private bool CanAddFolderLayer => !_shotFilterActive && (DrawingScene() is not null || _sceneDefinition is not null);

    private void HandleTimelineChanged(object? sender, EventArgs e)
    {
        if (TimelineTrackStructureChanged())
        {
            InvalidateTimelineStructureCache();
            PruneCollapsedLayerGroupIds();
            DetectLayerCollectionFeedback();
            CaptureKnownTrackStructure();
        }
        UpdateFrameBoundsForTimelineChange();
        RefreshOnionSkinControls();
        EnsureActiveTrackVisible();
        EnsureCurrentFrameVisible();
        UpdateSelectedTweenFromFrameSelection(forceNotification: _selectedTween is not null);
        Invalidate();
    }

    private bool TimelineTrackStructureChanged()
    {
        if (_knownTrackStructureIds.Length != TrackCount) return true;
        for (var trackIndex = 0; trackIndex < TrackCount; trackIndex++)
        {
            if (!string.Equals(
                    _knownTrackStructureIds[trackIndex],
                    _timeline.Tracks[trackIndex].Id,
                    StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private void CaptureKnownTrackStructure()
    {
        _knownTrackStructureIds = _timeline.Tracks.Select(track => track.Id).ToArray();
    }

    private void UpdateFrameBoundsForTimelineChange()
    {
        var oldLastFrame = Math.Max(0, _knownFrameCount - 1);
        var followedTimelineEnd = _knownFrameCount <= 0 || _endFrame >= oldLastFrame;
        _knownFrameCount = FrameCount;
        var newLastFrame = Math.Max(0, _knownFrameCount - 1);
        ResetFrameSelectionGeometry();
        _startFrame = Math.Clamp(_startFrame, 0, newLastFrame);
        _endFrame = followedTimelineEnd
            ? newLastFrame
            : Math.Clamp(_endFrame, _startFrame, newLastFrame);
        _currentFrame = Math.Clamp(_currentFrame, StartFrame, EndFrame);
        BindPostTracks();

        if (!string.IsNullOrWhiteSpace(_activeTrackId) && _timeline.FindTrack(_activeTrackId) is null)
        {
            _activeTrackId = TrackCount > 0 ? _timeline.Tracks[0].Id : null;
        }

        _selectedFrameCells.RemoveWhere(cell => TrackIndexForId(cell.TrackId) < 0 || cell.Frame < _startFrame);
        if (_selectionAnchor is { } anchor && !_selectedFrameCells.Contains(anchor)) _selectionAnchor = null;
    }

    private void EnsureActiveTrackVisible()
    {
        var layout = CreateLayout();
        var capacity = VisibleTrackCapacity(layout);
        var active = GetActiveTrackIndex();
        ExpandAncestorsForTrack(active);
        var activePosition = VisibleTrackPosition(active);
        if (activePosition < 0)
        {
            SetFirstVisibleTrack(0, invalidate: false);
        }
        else if (activePosition < _firstVisibleTrack)
        {
            SetFirstVisibleTrack(activePosition, invalidate: false);
        }
        else if (activePosition >= _firstVisibleTrack + capacity)
        {
            SetFirstVisibleTrack(activePosition - capacity + 1, invalidate: false);
        }
        else
        {
            SetFirstVisibleTrack(_firstVisibleTrack, invalidate: false);
        }
    }

    private void SetFirstVisibleFrame(int frame, bool invalidate = true)
    {
        var layout = CreateLayout();
        var maxFirst = MaximumFirstVisibleFrame(layout);
        var next = Math.Clamp(frame, StartFrame, maxFirst);
        if (_firstVisibleFrame == next) return;
        _firstVisibleFrame = next;
        SyncAudioWindow(layout);
        if (invalidate) InvalidateFrameViewport();
    }

    /// <summary>
    /// Converts how far the pointer sits outside the track viewport into a frame step so a held
    /// playhead drag keeps scrolling at a steady pace instead of one frame per mouse move.
    /// The step grows with the overshoot but is capped at one visible span, so a fast flick
    /// cannot jump the timeline to an unrelated region.
    /// </summary>
    private int PlayheadEdgeScrollFrames(int overshootPixels, TimelineLayout layout)
    {
        var cellWidth = Math.Max(1, _frameCellWidth);
        return Math.Clamp(1 + overshootPixels / cellWidth, 1, Math.Max(1, VisibleFrameCapacity(layout)));
    }

    private void SetFirstVisibleTrack(int track, bool invalidate = true)
    {
        var layout = CreateLayout();
        var maxFirst = MaximumFirstVisibleTrack(layout);
        var next = Math.Clamp(track, 0, maxFirst);
        if (_firstVisibleTrack == next) return;
        _firstVisibleTrack = next;
        if (invalidate) Invalidate(Rectangle.FromLTRB(0, layout.RowTop, layout.TrackRight, layout.RowBottom));
    }

    private bool TryGetTrackIndex(Point point, TimelineLayout layout, out int trackIndex)
    {
        trackIndex = -1;
        if (point.Y < layout.RowTop || point.Y >= layout.RowBottom) return false;
        var visibleRow = (point.Y - layout.RowTop) / _rowHeight;
        var visibleTracks = VisibleTrackIndices();
        var visiblePosition = _firstVisibleTrack + visibleRow;
        if (visiblePosition < 0 || visiblePosition >= visibleTracks.Count) return false;
        trackIndex = visibleTracks[visiblePosition];
        return true;
    }

    private (long Left, long Right) LoopRangePixels(TimelineLayout layout)
    {
        var (start, end) = _loopRangePreview ?? _loopRange;
        return (layout.TrackLeft + ((long)start - _firstVisibleFrame) * _frameCellWidth,
            layout.TrackLeft + ((long)end + 1 - _firstVisibleFrame) * _frameCellWidth);
    }

    private LoopRangeEdge HitTestLoopRangeEdge(Point point, TimelineLayout layout)
    {
        if (!LoopPlayback || point.Y < HeaderHeight || point.Y >= FrameRulerTop - 1
            || point.X < layout.TrackLeft || point.X >= layout.TrackRight) return LoopRangeEdge.None;

        var (left, right) = LoopRangePixels(layout);
        var grab = ScaleTimelineMetric(8);
        var startDistance = left >= layout.TrackLeft && left < layout.TrackRight
            ? Math.Abs(point.X - left) : long.MaxValue;
        var endDistance = right > layout.TrackLeft && right <= layout.TrackRight
            ? Math.Abs(point.X - (right - 1)) : long.MaxValue;
        if (Math.Min(startDistance, endDistance) > grab) return LoopRangeEdge.None;
        return startDistance <= endDistance ? LoopRangeEdge.Start : LoopRangeEdge.End;
    }

    private bool TryBeginLoopRangeDrag(Point point, TimelineLayout layout)
    {
        var edge = HitTestLoopRangeEdge(point, layout);
        if (edge == LoopRangeEdge.None) return false;

        Focus();
        ClearGutterSplitterHover(layout);
        _draggingLoopRangeEdge = edge;
        _loopRangePreview = _loopRange;
        var (left, right) = LoopRangePixels(layout);
        _loopRangeGrabOffset = point.X - (edge == LoopRangeEdge.Start ? left : right);
        Capture = true;
        Cursor = Cursors.SizeWE;
        return true;
    }

    private void UpdateLoopRangeDrag(int x, TimelineLayout layout)
    {
        if (_loopRangePreview is not { } preview) return;
        var lastFrame = Math.Max(0, Context.FrameCount - 1);
        var boundary = _firstVisibleFrame + (long)Math.Round(
            (x - _loopRangeGrabOffset - layout.TrackLeft) / (double)_frameCellWidth,
            MidpointRounding.AwayFromZero);
        var next = _draggingLoopRangeEdge == LoopRangeEdge.Start
            ? ((int)Math.Clamp(boundary, 0, preview.End), preview.End)
            : (preview.Start, (int)Math.Clamp(boundary - 1, preview.Start, Math.Max(preview.Start, lastFrame)));
        if (next == preview) return;
        _loopRangePreview = next;
        Invalidate(layout.RulerBounds);
    }

    private bool EndLoopRangeDrag(bool commit)
    {
        if (_loopRangePreview is not { } preview) return false;
        _loopRangePreview = null;
        _draggingLoopRangeEdge = LoopRangeEdge.None;
        if (Capture) Capture = false;
        Cursor = BlackArrowCursor;
        if (commit && preview != _loopRange) LoopRangeRequested?.Invoke(this, preview);
        Invalidate(CreateLayout().RulerBounds);
        return true;
    }

    private int FrameFromX(int x, TimelineLayout layout)
    {
        var column = (Math.Clamp(x, layout.TrackLeft, Math.Max(layout.TrackLeft, layout.TrackRight - 1)) - layout.TrackLeft) / _frameCellWidth;
        var frame = Math.Min((long)_firstVisibleFrame + column, MaximumSelectableFrame(layout));
        return Math.Max(StartFrame, (int)frame);
    }

    private int VisibleFrameCapacity(TimelineLayout layout)
    {
        return Math.Max(1, (layout.TrackRight - layout.TrackLeft) / _frameCellWidth);
    }

    private int VisibleFrameDrawCount(TimelineLayout layout)
    {
        return Math.Max(1, (int)Math.Ceiling((layout.TrackRight - layout.TrackLeft) / (double)_frameCellWidth));
    }

    private (int FirstColumn, int LastColumnExclusive) VisibleFramePaintRange(
        TimelineLayout layout,
        Rectangle clipBounds,
        bool includeLeadingColumn = false)
    {
        var columnCount = VisibleFrameDrawCount(layout);
        if (clipBounds.Right <= layout.TrackLeft || clipBounds.Left >= layout.TrackRight)
        {
            return (0, 0);
        }

        var first = Math.Clamp((clipBounds.Left - layout.TrackLeft) / _frameCellWidth, 0, columnCount);
        if (includeLeadingColumn && first > 0) first--;
        var last = Math.Clamp(
            (int)Math.Ceiling((clipBounds.Right - layout.TrackLeft) / (double)_frameCellWidth),
            first,
            columnCount);
        return (first, last);
    }

    private void InvalidateFrameTransition(TimelineLayout layout, int previousFrame, int nextFrame)
    {
        using var navigationTrace = NavigationTrace.Measure();
        _invalidatingPlayhead = true;
        try
        {
            InvalidateCursorTimeTransition(layout, previousFrame, nextFrame);
            var previous = RulerFrameBounds(layout, previousFrame);
            var next = RulerFrameBounds(layout, nextFrame);
            // Adjacent steps already share one Win32 paint rectangle. Send
            // one invalidation, keeping distant jumps as separate regions.
            if (previous.IntersectsWith(next))
            {
                var strip = Rectangle.Union(previous, next);
                strip.Height = layout.RowBottom - strip.Top;
                Invalidate(strip);
            }
            else
            {
                if (!previous.IsEmpty) Invalidate(previous);
                if (!next.IsEmpty) Invalidate(next);
                InvalidateFrameColumn(layout, previousFrame);
                InvalidateFrameColumn(layout, nextFrame);
            }
            InvalidateOnionSkinRangeTransition(layout, previousFrame, nextFrame);
        }
        finally { _invalidatingPlayhead = false; }
    }

    private void InvalidateFrameViewport()
    {
        var layout = CreateLayout();
        var bounds = new Rectangle(layout.TrackLeft, HeaderHeight,
            Math.Max(0, Width - layout.TrackLeft), Math.Max(0, Height - HeaderHeight));
        if (bounds.Width > 0 && bounds.Height > 0) Invalidate(bounds);
    }

    private void InvalidateCursorTimeTransition(TimelineLayout layout, int previousFrame, int nextFrame)
    {
        var area = CursorTimeArea(layout);
        var previous = CursorTimeBoundsInArea(area, previousFrame);
        var next = CursorTimeBoundsInArea(area, nextFrame);
        // Both labels are right-aligned in the same gap. The wider one also
        // clears all of the old text when the time crosses a digit boundary.
        var dirty = previous.Width > next.Width ? previous : next;
        if (!dirty.IsEmpty) Invalidate(dirty);
    }

    private Rectangle RulerFrameBounds(TimelineLayout layout, int frame)
    {
        var column = frame - _firstVisibleFrame;
        var columnCount = VisibleFrameDrawCount(layout);
        if (column < -1 || column > columnCount) return Rectangle.Empty;

        var margin = Math.Max(2, ScaleTimelineMetric(5));
        var left = (int)Math.Clamp(
            (long)layout.TrackLeft + ((long)column - 1) * _frameCellWidth - margin,
            layout.TrackLeft,
            layout.TrackRight);
        var right = (int)Math.Clamp(
            (long)layout.TrackLeft + ((long)column + 2) * _frameCellWidth + margin,
            layout.TrackLeft,
            layout.TrackRight);
        var bounds = Rectangle.FromLTRB(left, HeaderHeight, right, layout.RowTop);
        var labelBounds = PlayheadFrameLabelBounds(layout, frame);
        if (!labelBounds.IsEmpty)
        {
            var labelPaintBounds = Rectangle.Intersect(ClientRectangle,
                Rectangle.Inflate(Rectangle.Ceiling(labelBounds), 2, 2));
            if (!labelPaintBounds.IsEmpty) bounds = Rectangle.Union(bounds, labelPaintBounds);
        }
        return bounds.Width > 0 && bounds.Height > 0 ? bounds : Rectangle.Empty;
    }

    private void InvalidateOnionSkinRangeTransition(
        TimelineLayout layout,
        int previousFrame,
        int nextFrame)
    {
        if (!TryGetOnionSkinRange(out var previousFrames, out var nextFrames, out var enabled) || !enabled)
        {
            return;
        }

        var firstFrame = Math.Min(
            Math.Max(StartFrame, previousFrame - previousFrames),
            Math.Max(StartFrame, nextFrame - previousFrames));
        var lastFrame = Math.Max(
            Math.Min(EndFrame, previousFrame + nextFrames),
            Math.Min(EndFrame, nextFrame + nextFrames));
        var margin = Math.Max(2, ScaleTimelineMetric(7));
        var left = (int)Math.Clamp(
            (long)layout.TrackLeft + ((long)firstFrame - _firstVisibleFrame) * _frameCellWidth - margin,
            layout.TrackLeft,
            layout.TrackRight);
        var right = (int)Math.Clamp(
            (long)layout.TrackLeft + ((long)lastFrame - _firstVisibleFrame + 1) * _frameCellWidth + margin,
            layout.TrackLeft,
            layout.TrackRight);
        if (right > left) Invalidate(Rectangle.FromLTRB(left, HeaderHeight, right, layout.RowTop));
    }

    private void InvalidateFrameColumn(TimelineLayout layout, int frame)
    {
        var column = frame - _firstVisibleFrame;
        if (column < 0 || column >= VisibleFrameDrawCount(layout)) return;
        var margin = Math.Max(1, ScaleTimelineMetric(3));
        var left = Math.Max(layout.TrackLeft, layout.TrackLeft + column * _frameCellWidth - margin);
        var right = Math.Min(layout.TrackRight, layout.TrackLeft + (column + 1) * _frameCellWidth + margin);
        Invalidate(Rectangle.FromLTRB(left, layout.RowTop, right, layout.RowBottom));
    }

    private void InvalidateTrackRow(TimelineLayout layout, int trackIndex)
    {
        var visiblePosition = VisibleTrackPosition(trackIndex);
        var visibleRow = visiblePosition - _firstVisibleTrack;
        if (visibleRow < 0 || visibleRow >= VisibleTrackCapacity(layout)) return;
        var top = layout.RowTop + visibleRow * _rowHeight;
        Invalidate(new Rectangle(0, top, layout.TrackRight, Math.Min(_rowHeight, layout.RowBottom - top)));
    }

    private int MaximumSelectableFrame(TimelineLayout layout)
    {
        var last = Math.Max(EndFrame, _knownFrameCount - 1);
        // Extra space for editing an audio tail does not extend scene playback or export.
        if (layout.ScrollTop > layout.RowBottom && _lastAudioSample > 0)
            last = Math.Max(last, DubbingTimeline.FrameAtSample(_lastAudioSample - 1, PlaybackFps));
        return (int)Math.Min(int.MaxValue, (long)last + VisibleFrameDrawCount(layout));
    }

    private int MaximumFirstVisibleFrame(TimelineLayout layout)
    {
        return Math.Max(StartFrame, MaximumSelectableFrame(layout) - VisibleFrameDrawCount(layout) + 1);
    }

    private int MaximumFirstVisibleTrack(TimelineLayout layout) =>
        Math.Max(0, VisibleTrackCount() - Math.Max(1, (layout.RowBottom - layout.RowTop) / _rowHeight));

    private int VisibleTrackCapacity(TimelineLayout layout) =>
        (int)Math.Ceiling((layout.RowBottom - layout.RowTop) / (double)_rowHeight);

    private int LayerGutterRight(TimelineLayout layout) => layout.TrackLeft - MotionParentingColumnWidth;

    private int LayerControlsLeft(int gutterRight) => gutterRight - LayerControlsWidth
        - ScaleTimelineMetric(MotionParentingAvailable && !_shotFilterActive ? 30 : 3);

    private TimelineLayout CreateLayout() => CreateLayout(DockContentBounds);

    private TimelineLayout CreateLayout(Rectangle content)
    {
        // The gutter honours the width the operator dragged it to, but never gives up the frames it
        // would take to show a usable timeline.
        var availableGutter = Math.Max(MinimumGutterWidth, content.Width - _frameCellWidth * 5 - MotionParentingColumnWidth);
        var trackLeft = content.Left + Math.Clamp(_gutterWidth, MinimumGutterWidth, Math.Min(MaximumGutterWidth, availableGutter));
        trackLeft += MotionParentingColumnWidth;
        var trackRight = Math.Max(trackLeft + 1, content.Right - 1);
        var rowTop = HeaderHeight + RulerHeight;
        var scrollTop = Math.Max(rowTop, content.Bottom - HorizontalScrollHeight);
        var rowBottom = scrollTop - AudioHeight(scrollTop - rowTop);
        return new TimelineLayout(
            trackLeft,
            trackRight,
            rowTop,
            rowBottom,
            scrollTop,
            content.Bottom,
            Rectangle.FromLTRB(content.Left, content.Top, content.Right, HeaderHeight),
            Rectangle.FromLTRB(content.Left, HeaderHeight, trackLeft, scrollTop),
            new Rectangle(trackLeft, HeaderHeight, Math.Max(0, trackRight - trackLeft), RulerHeight),
            new Rectangle(trackLeft, rowTop, Math.Max(0, trackRight - trackLeft), Math.Max(0, rowBottom - rowTop)));
    }

    private ScrollGeometry GetHorizontalScrollGeometry(TimelineLayout layout)
    {
        var bounds = new Rectangle(
            layout.TrackLeft,
            layout.ScrollTop,
            Math.Max(1, layout.TrackRight - layout.TrackLeft),
            Math.Max(1, layout.ContentBottom - layout.ScrollTop));
        var decrease = new Rectangle(bounds.Left, bounds.Top, Math.Min(HorizontalScrollArrowWidth, bounds.Width), bounds.Height);
        var increase = new Rectangle(Math.Max(bounds.Left, bounds.Right - HorizontalScrollArrowWidth), bounds.Top, Math.Min(HorizontalScrollArrowWidth, bounds.Width), bounds.Height);
        var trackLeft = Math.Min(bounds.Right, decrease.Right + 2);
        var trackRight = Math.Max(trackLeft, increase.Left - 2);
        var track = Rectangle.FromLTRB(trackLeft, bounds.Top + 3, trackRight, Math.Max(bounds.Top + 4, bounds.Bottom - 3));
        var visibleFrames = VisibleFrameDrawCount(layout);
        var maxValue = Math.Max(0, MaximumFirstVisibleFrame(layout) - StartFrame);
        var total = Math.Max(1L, (long)maxValue + visibleFrames);
        var thumbWidth = maxValue == 0
            ? track.Width
            : Math.Clamp((int)Math.Round(track.Width * Math.Min(1d, visibleFrames / (double)total)), 24, Math.Max(24, track.Width));
        thumbWidth = Math.Min(track.Width, thumbWidth);
        var travel = Math.Max(0, track.Width - thumbWidth);
        var position = maxValue == 0 ? 0d : (_firstVisibleFrame - StartFrame) / (double)maxValue;
        var thumbLeft = track.Left + (int)Math.Round(Math.Clamp(position, 0d, 1d) * travel);
        var thumb = new Rectangle(thumbLeft, track.Top, thumbWidth, track.Height);
        return new ScrollGeometry(bounds, decrease, increase, track, thumb, maxValue);
    }

    private Rectangle SoloButtonBounds(TimelineLayout layout)
    {
        var all = AllButtonBounds(layout);
        var width = ScaleTimelineMetric(SoloButtonWidth);
        var height = ScaleTimelineMetric(24);
        return new Rectangle(Math.Max(4, all.Left - width - ScaleTimelineMetric(2)),
            ToolbarTop + (ToolbarHeaderHeight - height) / 2, width, height);
    }

    /// <summary>Unlock-selected button, placed immediately left of the solo button.</summary>
    private Rectangle SoloUnlockButtonBounds(TimelineLayout layout)
    {
        var solo = SoloButtonBounds(layout);
        var width = ScaleTimelineMetric(SoloButtonWidth);
        var height = ScaleTimelineMetric(24);
        return new Rectangle(Math.Max(4, solo.Left - width - ScaleTimelineMetric(2)),
            ToolbarTop + (ToolbarHeaderHeight - height) / 2, width, height);
    }

    private Rectangle AddLayerButtonBounds(TimelineLayout layout)
    {
        var soloUnlock = SoloUnlockButtonBounds(layout);
        var width = ScaleTimelineMetric(AddLayerButtonWidth);
        var height = ScaleTimelineMetric(24);
        return new Rectangle(Math.Max(4, soloUnlock.Left - width - ScaleTimelineMetric(12)),
            ToolbarTop + (ToolbarHeaderHeight - height) / 2, width, height);
    }

    private Rectangle AddFolderLayerButtonBounds(TimelineLayout layout)
    {
        var addLayer = AddLayerButtonBounds(layout);
        return new Rectangle(
            Math.Max(4, addLayer.Left - addLayer.Width - ScaleTimelineMetric(2)),
            addLayer.Top,
            addLayer.Width,
            addLayer.Height);
    }

    private Rectangle AllButtonBounds(TimelineLayout layout)
    {
        // The compact group follows the title icon and stays independent of the draggable gutter.
        var width = ScaleTimelineMetric(AllButtonWidth);
        var height = ScaleTimelineMetric(24);
        return new Rectangle(Math.Max(4, HeaderControlsLeft() - width - ScaleTimelineMetric(20)),
            ToolbarTop + (ToolbarHeaderHeight - height) / 2, width, height);
    }

    private HeaderCommand HeaderCommandAt(Point point, TimelineLayout layout)
    {
        if (_shotFilterActive) return HeaderCommand.None;
        if (AddLayerButtonBounds(layout).Contains(point)) return HeaderCommand.AddLayer;
        if (CanAddFolderLayer && AddFolderLayerButtonBounds(layout).Contains(point)) return HeaderCommand.AddFolderLayer;
        if (SoloButtonBounds(layout).Contains(point)) return HeaderCommand.Solo;
        if (AllButtonBounds(layout).Contains(point)) return HeaderCommand.All;
        if (point.Y >= HeaderHeight && point.Y < layout.RowTop)
        {
            var controlOffset = point.X - LayerControlsLeft(LayerGutterRight(layout));
            if (controlOffset is >= 0 and < VisibilityColumnWidth) return HeaderCommand.AllVisibility;
            if (controlOffset is >= VisibilityColumnWidth and < LockColumnRight) return HeaderCommand.AllLocks;
            if (controlOffset is >= LockColumnRight and < LayerControlsWidth) return HeaderCommand.AllOutlines;
        }

        return HeaderCommand.None;
    }

    private bool IsOnionSkinControlsAvailable()
    {
        if (_shotFilterActive) return false;
        // Drawing timelines expose onion skin through their own scene; the scene
        // composition timeline carries the equivalent state on the scene definition.
        return DrawingScene() is not null || _sceneDefinition is not null;
    }

    private static Label CreateHeaderLabel(string text, string accessibleName)
    {
        return new Label
        {
            Text = text,
            AutoSize = false,
            Height = Theme.ControlHeightCompact,
            BackColor = Theme.Panel,
            ForeColor = Theme.SecondaryText,
            Font = Theme.UiFont(8.5f),
            TextAlign = ContentAlignment.MiddleLeft,
            AccessibleName = accessibleName
        };
    }

    private static Label CreateOnionSkinRangeLabel(string text)
    {
        return CreateHeaderLabel(text, $"{text} onion skin range");
    }

    private static ModernNumericUpDown CreateOnionSkinRangeInput(string accessibleName)
    {
        var input = new ModernNumericUpDown
        {
            Minimum = 0,
            Maximum = VectorScene.MaximumOnionSkinFrames,
            DecimalPlaces = 0,
            Increment = 1,
            Height = Theme.ControlHeightCompact,
            AccessibleName = accessibleName
        };
        Theme.StyleNumeric(input);
        return input;
    }



    private static ModernSlider CreateFrameWidthSlider()
    {
        return new ModernSlider
        {
            Minimum = MinimumFrameCellWidth,
            Maximum = MaximumFrameCellWidth,
            SmallChange = 1,
            LargeChange = 4,
            TickFrequency = 4,
            Value = FrameCellWidth,
            Height = Theme.ControlHeightCompact,
            BackColor = Theme.Panel,
            AccessibleName = "Timeline frame width"
        };
    }

    private static ModernNumericUpDown CreateFrameWidthInput()
    {
        var input = new ModernNumericUpDown
        {
            Minimum = MinimumFrameCellWidth,
            Maximum = MaximumFrameCellWidth,
            DecimalPlaces = 0,
            Increment = 1,
            Value = FrameCellWidth,
            Suffix = " px",
            ShowSuffix = true,
            Height = Theme.ControlHeightCompact,
            AccessibleName = "Timeline frame width in pixels"
        };
        Theme.StyleNumeric(input);
        ModernSlider.StyleReadout(input);
        return input;
    }

    private static ModernSlider CreateFrameHeightSlider() => new()
    {
        Minimum = (int)TimelineFrameHeightPreset.Low,
        Maximum = (int)TimelineFrameHeightPreset.High,
        SmallChange = 1,
        LargeChange = 1,
        TickFrequency = 1,
        Value = (int)TimelineFrameHeightPreset.Medium,
        Height = Theme.ControlHeightCompact,
        BackColor = Theme.Panel,
        AccessibleName = "Timeline frame height preset"
    };

    private static SvgToggleButton CreateTimelineToggle(SvgIconKind icon, string name, int iconSize = 20) => new(icon, name)
    {
        IconOnly = true,
        ShowCheckedBackground = true,
        IconSize = iconSize,
        Height = Theme.ControlHeightCompact
    };

    private void UpdatePlaybackToolTips()
    {
        var playText = UiLocalization.T(IsPlaying ? "Pause animation" : "Play animation");
        var loopText = UiLocalization.T("Loop playback");
        _playbackButton.AccessibleName = playText;
        _loopPlaybackButton.AccessibleName = loopText;
        _layerControlToolTip.SetToolTip(_playbackButton, playText);
        _layerControlToolTip.SetToolTip(_loopPlaybackButton, loopText);
    }

    private void LayoutHeaderControls(TimelineLayout layout, bool onionSkinAvailable)
    {
        if (_switchingWorkspace || _resizeHeaderImage is not null || _postTracks?.PostScene != null) return;
        LayoutTabGroupControls(layout);
        LayoutMotionParentToggle(layout);
        SetControlVisible(_soloUnlockButton, !_shotFilterActive);
        SetControlBounds(_soloUnlockButton, SoloUnlockButtonBounds(layout));
        var soloUnlockName = UiLocalization.T("Unlock only the selected layers");
        if (_soloUnlockButton.AccessibleName != soloUnlockName)
        {
            _soloUnlockButton.AccessibleName = soloUnlockName;
            _layerControlToolTip.SetToolTip(_soloUnlockButton, soloUnlockName);
        }
        var layoutKey = new HeaderLayoutKey(
            ClientSize.Width,
            _shotFilterActive,
            IsHandleCreated ? DeviceDpi : 96,
            onionSkinAvailable,
            IsAutoKeyframeAvailable(),
            MotionTrackToggleAvailable,
            MotionTrackRangeVisible,
            _frameWidthLabel.Text,
            _frameHeightLabel.Text,
            _autoKeyframeToggle.Text,
            _onionSkinToggle.Text,
            _motionTrackToggle.Text,
            _onionPreviousLabel.Text,
            _onionNextLabel.Text);
        if (_headerLayoutKey == layoutKey) return;
        _headerLayoutKey = layoutKey;
        UpdatePlaybackToolTips();
        var heightPresetName = UiLocalization.T("Timeline frame height preset");
        _frameHeightSlider.AccessibleName = heightPresetName;
        _layerControlToolTip.SetToolTip(_frameHeightSlider, heightPresetName);

        var frameWidthBounds = FrameWidthControlsBounds(layout, Rectangle.Empty);
        var referenceControlsRight = AnimationControlsLeft(layout) + AnimationControlsWidth() + PlaybackControlsReserve();
        if (frameWidthBounds.Left < referenceControlsRight) frameWidthBounds = Rectangle.Empty;
        var showFrameWidth = !frameWidthBounds.IsEmpty;
        SetControlVisible(_frameWidthLabel, showFrameWidth);
        SetControlVisible(_frameWidthSlider, showFrameWidth);
        SetControlVisible(_frameWidthInput, showFrameWidth);
        if (showFrameWidth)
        {
            var left = frameWidthBounds.Left;
            var labelWidth = FrameWidthLabelWidth();
            var sliderWidth = FrameWidthSliderWidth();
            var gap = ScaleTimelineMetric(4);
            SetControlBounds(_frameWidthLabel, new Rectangle(left, frameWidthBounds.Top, labelWidth, frameWidthBounds.Height));
            left += labelWidth;
            SetControlBounds(_frameWidthSlider, new Rectangle(left, frameWidthBounds.Top, sliderWidth, frameWidthBounds.Height));
            left += sliderWidth + gap;
            SetControlBounds(_frameWidthInput, new Rectangle(left, frameWidthBounds.Top, FrameWidthNumericWidth(), frameWidthBounds.Height));
        }

        var frameHeightAnchor = showFrameWidth ? frameWidthBounds : Rectangle.Empty;
        var frameHeightBounds = FrameHeightControlsBounds(layout, frameHeightAnchor);
        if (frameHeightBounds.Left < referenceControlsRight) frameHeightBounds = Rectangle.Empty;
        var showFrameHeight = !frameHeightBounds.IsEmpty;
        SetControlVisible(_frameHeightLabel, showFrameHeight);
        SetControlVisible(_frameHeightSlider, showFrameHeight);
        if (showFrameHeight)
        {
            var labelWidth = FrameHeightLabelWidth();
            SetControlBounds(
                _frameHeightLabel,
                new Rectangle(frameHeightBounds.Left, frameHeightBounds.Top, labelWidth, frameHeightBounds.Height));
            SetControlBounds(
                _frameHeightSlider,
                new Rectangle(
                    frameHeightBounds.Left + labelWidth,
                    frameHeightBounds.Top,
                    FrameHeightSliderWidth(),
                    frameHeightBounds.Height));
        }

        var onionSkinAnchor = showFrameHeight ? frameHeightBounds : frameHeightAnchor;
        var onionBounds = onionSkinAvailable ? OnionSkinControlsBounds(layout, onionSkinAnchor) : Rectangle.Empty;
        var motionBounds = MotionTrackControlsBounds(layout);
        var autoKeyBounds = AutoKeyframeControlsBounds(layout);
        LayoutOnionSkinControls(onionBounds);
        SetControlVisible(_motionTrackToggle, !motionBounds.IsEmpty);
        if (!motionBounds.IsEmpty) SetControlBounds(_motionTrackToggle, motionBounds);
        LayoutAutoKeyframeControl(autoKeyBounds);
        var animationRight = Math.Max(HeaderControlsLeft(), Math.Max(onionBounds.Right, Math.Max(motionBounds.Right, autoKeyBounds.Right)));
        LayoutPlaybackControls(layout, onionSkinAnchor, animationRight);
    }

    private int PlaybackControlsReserve() => 2 * ScaleTimelineMetric(30) + ScaleTimelineMetric(20);

    private void LayoutPlaybackControls(TimelineLayout layout, Rectangle sizeControls, int animationRight)
    {
        var leftLimit = animationRight + ScaleTimelineMetric(14);
        var rightLimit = (sizeControls.IsEmpty ? layout.TrackRight : sizeControls.Left) - ScaleTimelineMetric(6);
        var buttonWidth = ScaleTimelineMetric(30);
        var visible = rightLimit - leftLimit >= buttonWidth * 2;
        SetControlVisible(_playbackButton, visible);
        SetControlVisible(_loopPlaybackButton, visible);
        if (!visible) return;
        var left = Math.Clamp(ClientSize.Width / 2 - buttonWidth, leftLimit, rightLimit - buttonWidth * 2);
        SetControlBounds(_loopPlaybackButton, new Rectangle(left, ToolbarControlTop, buttonWidth, ToolbarControlHeight));
        SetControlBounds(_playbackButton, new Rectangle(left + buttonWidth, ToolbarControlTop, buttonWidth, ToolbarControlHeight));
    }

    private Rectangle OnionSkinControlsBounds(TimelineLayout layout, Rectangle rightControlsBounds)
    {
        var controlsWidth = OnionSkinControlsWidth();
        var right = (rightControlsBounds.IsEmpty ? layout.TrackRight : rightControlsBounds.Left) - PlaybackControlsReserve();
        if (!IsOnionSkinControlsAvailable())
        {
            return Rectangle.Empty;
        }

        var left = MotionTrackClusterFloor(layout);
        if (left + controlsWidth > right)
        {
            controlsWidth = OnionSkinToggleWidth();
            if (left + controlsWidth > right) return Rectangle.Empty;
        }

        return new Rectangle(left, ToolbarControlTop, controlsWidth, ToolbarControlHeight);
    }

    /// <summary>
    /// Horizontal space the motion-track cluster contributes to the header's left cluster: the toggle
    /// plus, while a track is presented, its absolute frame range inputs.
    /// </summary>
    private int MotionTrackClusterFootprint() => MotionTrackToggleWidth();

    /// <summary>
    /// Left edge the header control row is measured from. It is deliberately independent of the live
    /// gutter width: dragging the layer-name column below must not shift — or drop — the toggle row
    /// above the frames, in either direction.
    /// </summary>
    private int HeaderControlsLeft() => _shotFilterActive
        ? DockContentBounds.Left + CameraHeaderAnchorWidth + ScaleTimelineMetric(8)
        : TimelineTitleIconBounds().Right
            + ScaleTimelineMetric(12 + AddLayerButtonWidth + 2 + AddLayerButtonWidth + 2 + 12 + SoloButtonWidth + 2 + SoloButtonWidth + 2 + SoloButtonWidth + 2 + AllButtonWidth + 20);

    // Keep the animation group centered independently of the draggable layer gutter.
    private int MotionTrackSlotLeft(TimelineLayout layout)
    {
        var autoKeyframeBounds = AutoKeyframeControlsBounds(layout);
        return autoKeyframeBounds.IsEmpty
            ? AnimationControlsLeft(layout)
            : autoKeyframeBounds.Right + ScaleTimelineMetric(6);
    }

    private int AnimationControlsWidth()
    {
        var width = IsAutoKeyframeAvailable() ? AutoKeyframeToggleWidth() : 0;
        if (IsOnionSkinControlsAvailable())
            width += (width > 0 ? ScaleTimelineMetric(6) : 0) + MotionTrackToggleWidth() + ScaleTimelineMetric(6) + OnionSkinControlsWidth();
        return width;
    }

    private int AnimationControlsLeft(TimelineLayout layout)
    {
        var width = AnimationControlsWidth();
        var minimumLeft = HeaderControlsLeft();
        var maximumLeft = Math.Max(minimumLeft, layout.TrackRight - width - PlaybackControlsReserve());
        // Keep editing tools to the left of the centered loop/play pair.
        var preferredLeft = ClientSize.Width / 2 - ScaleTimelineMetric(30 + 28) - width;
        return Math.Clamp(preferredLeft, minimumLeft, maximumLeft);
    }

    /// <summary>
    /// Leftmost x the onion-skin group may occupy while still leaving the motion-track toggle its
    /// own slot between Auto Key and the group.
    /// </summary>
    private int MotionTrackClusterFloor(TimelineLayout layout)
    {
        return MotionTrackSlotLeft(layout) + MotionTrackClusterFootprint() + ScaleTimelineMetric(6);
    }

    private Rectangle AutoKeyframeControlsBounds(TimelineLayout layout)
    {
        if (!IsAutoKeyframeAvailable()) return Rectangle.Empty;
        var controlsWidth = AutoKeyframeToggleWidth();
        var left = AnimationControlsLeft(layout);
        if (layout.TrackRight - left < controlsWidth + PlaybackControlsReserve()) return Rectangle.Empty;
        return new Rectangle(left, ToolbarControlTop, controlsWidth, ToolbarControlHeight);
    }

    private Rectangle FrameWidthControlsBounds(TimelineLayout layout, Rectangle rightControlsBounds)
    {
        var controlsWidth = FrameWidthControlsWidth();
        var right = rightControlsBounds.IsEmpty
            ? layout.TrackRight - ScaleTimelineMetric(8)
            : rightControlsBounds.Left - ScaleTimelineMetric(8);
        return new Rectangle(
            right - controlsWidth,
            ToolbarControlTop,
            controlsWidth,
            ToolbarControlHeight);
    }

    private Rectangle FrameHeightControlsBounds(TimelineLayout layout, Rectangle rightControlsBounds)
    {
        var controlsWidth = FrameHeightControlsWidth();
        var right = rightControlsBounds.IsEmpty
            ? layout.TrackRight - ScaleTimelineMetric(8)
            : rightControlsBounds.Left - ScaleTimelineMetric(8);
        return new Rectangle(
            right - controlsWidth,
            ToolbarControlTop,
            controlsWidth,
            ToolbarControlHeight);
    }

    private void LayoutOnionSkinControls(Rectangle bounds)
    {
        var visible = !bounds.IsEmpty;
        var rangeVisible = visible && bounds.Width >= OnionSkinControlsWidth();
        SetControlVisible(_onionSkinToggle, visible);
        SetControlVisible(_onionPreviousLabel, rangeVisible);
        SetControlVisible(_onionPreviousFrames, rangeVisible);
        SetControlVisible(_onionNextLabel, rangeVisible);
        SetControlVisible(_onionNextFrames, rangeVisible);
        if (!visible) return;

        var left = bounds.Left;
        var toggleWidth = OnionSkinToggleWidth();
        var previousLabelWidth = OnionSkinLabelWidth(_onionPreviousLabel);
        var nextLabelWidth = OnionSkinLabelWidth(_onionNextLabel);
        var numericWidth = OnionSkinNumericWidth();
        var gap = ScaleTimelineMetric(8);
        var inputHeight = Math.Min(bounds.Height, ScaleTimelineMetric(Theme.ControlHeightCompact));
        var inputTop = bounds.Top + (bounds.Height - inputHeight) / 2;
        SetControlBounds(_onionSkinToggle, new Rectangle(left, bounds.Top, toggleWidth, bounds.Height));
        if (!rangeVisible) return;
        left += toggleWidth + ScaleTimelineMetric(24);
        SetControlBounds(_onionPreviousLabel, new Rectangle(left, bounds.Top, previousLabelWidth, bounds.Height));
        left += previousLabelWidth;
        SetControlBounds(_onionPreviousFrames, new Rectangle(left, inputTop, numericWidth, inputHeight));
        left += numericWidth + gap;
        SetControlBounds(_onionNextLabel, new Rectangle(left, bounds.Top, nextLabelWidth, bounds.Height));
        left += nextLabelWidth;
        SetControlBounds(_onionNextFrames, new Rectangle(left, inputTop, numericWidth, inputHeight));
    }

    private Rectangle MotionTrackControlsBounds(TimelineLayout layout)
    {
        if (!IsOnionSkinControlsAvailable()) return Rectangle.Empty;
        var controlsWidth = MotionTrackToggleWidth();
        var left = MotionTrackSlotLeft(layout);
        if (layout.TrackRight - left < controlsWidth) return Rectangle.Empty;
        return new Rectangle(
            left,
            ToolbarControlTop,
            controlsWidth,
            ToolbarControlHeight);
    }

    private int MotionTrackToggleWidth()
    {
        return ScaleTimelineMetric(32);
    }

    private void LayoutAutoKeyframeControl(Rectangle bounds)
    {
        _layerControlToolTip.SetToolTip(_autoKeyframeToggle, UiLocalization.T("Automatically insert a keyframe before canvas edits"));
        var available = IsAutoKeyframeAvailable();
        if (_autoKeyframeToggle.Enabled != available) _autoKeyframeToggle.Enabled = available;
        SetControlVisible(_autoKeyframeToggle, !bounds.IsEmpty);
        if (!bounds.IsEmpty) SetControlBounds(_autoKeyframeToggle, bounds);
    }

    private bool IsAutoKeyframeAvailable() =>
        DrawingScene() is not null
        || IsSceneLightTrack(GetActiveTrackIndex())
        || IsSceneShotTrack(GetActiveTrackIndex())
        // Scene composition tracks materialize keyframes before instance, light,
        // mask and tween edits, so the toggle is meaningful there as well.
        || _sceneDefinition is not null;

    private static void SetControlVisible(Control control, bool visible)
    {
        if (control.Visible != visible) control.Visible = visible;
    }

    private static void SetControlBounds(Control control, Rectangle bounds)
    {
        if (control.Bounds != bounds) control.Bounds = bounds;
    }

    private void RaiseOnionSkinRangeChanged()
    {
        if (_updatingOnionSkinControls) return;
        if (MotionTrackRangeVisible)
        {
            // Same inputs, other meaning: while a track is presented these hold its absolute window.
            MotionTrackRangeChanged?.Invoke(
                this,
                new TimelineMotionTrackRangeChangedEventArgs(
                    (int)_onionPreviousFrames.Value,
                    (int)_onionNextFrames.Value));
            return;
        }

        OnionSkinRangeChanged?.Invoke(
            this,
            new TimelineOnionSkinRangeChangedEventArgs((int)_onionPreviousFrames.Value, (int)_onionNextFrames.Value));
    }

    /// <summary>
    /// Interaction notices for the shared inputs. In absolute mode the inputs only steer view state,
    /// so there is no onion-skin edit for the workbench to open an undo session for.
    /// </summary>
    private void RaiseOnionSkinRangeInteraction(EventHandler? handler)
    {
        if (MotionTrackRangeVisible) return;
        handler?.Invoke(this, EventArgs.Empty);
    }

    private int OnionSkinControlsWidth()
    {
        var gap = ScaleTimelineMetric(8);
        return OnionSkinToggleWidth()
            + OnionSkinLabelWidth(_onionPreviousLabel)
            + OnionSkinNumericWidth()
            + OnionSkinLabelWidth(_onionNextLabel)
            + OnionSkinNumericWidth()
            + ScaleTimelineMetric(24) + gap;
    }

    private int AutoKeyframeToggleWidth()
    {
        return ScaleTimelineMetric(32);
    }

    private int FrameWidthControlsWidth()
    {
        return FrameWidthLabelWidth()
            + FrameWidthSliderWidth()
            + FrameWidthNumericWidth()
            + ScaleTimelineMetric(4);
    }

    private int FrameHeightControlsWidth()
    {
        return FrameHeightLabelWidth() + FrameHeightSliderWidth();
    }

    private int FrameHeightLabelWidth()
    {
        return TextRenderer.MeasureText(
                _frameHeightLabel.Text,
                _frameHeightLabel.Font,
                Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width
            + ScaleTimelineMetric(8);
    }

    private int FrameHeightSliderWidth() => ScaleTimelineMetric(72);

    private int FrameWidthLabelWidth()
    {
        return TextRenderer.MeasureText(
                _frameWidthLabel.Text,
                _frameWidthLabel.Font,
                Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width
            + ScaleTimelineMetric(8);
    }

    private int FrameWidthSliderWidth() => ScaleTimelineMetric(84);

    private int FrameWidthNumericWidth() => ScaleTimelineMetric(52);

    private int OnionSkinToggleWidth()
    {
        return ScaleTimelineMetric(32);
    }

    private int OnionSkinLabelWidth(Label label)
    {
        var relativeText = UiLocalization.T(ReferenceEquals(label, _onionPreviousLabel) ? "Prev" : "Next");
        var absoluteText = UiLocalization.T(ReferenceEquals(label, _onionPreviousLabel) ? "Start" : "End");
        var relativeWidth = TextRenderer.MeasureText(
            relativeText,
            label.Font,
            Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        var absoluteWidth = TextRenderer.MeasureText(
            absoluteText,
            label.Font,
            Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        return Math.Max(relativeWidth, absoluteWidth) + ScaleTimelineMetric(4);
    }

    private int OnionSkinNumericWidth()
    {
        // The same controls show relative offsets or absolute frames. Reserve the
        // larger range in both modes so switching tools cannot shift their bounds.
        return TextRenderer.MeasureText(MaximumMotionTrackFrame.ToString(), _onionPreviousFrames.Font,
            Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + ScaleTimelineMetric(31);
    }

    private int ScaleTimelineMetric(int logicalPixels) =>
        ScaleTimelineMetric(logicalPixels, IsHandleCreated ? DeviceDpi : 96);

    private static int ScaleTimelineMetric(int logicalPixels, int dpi) =>
        Math.Max(1, (int)Math.Round(logicalPixels * dpi / 96f));

    private static void DrawHeaderButton(Graphics graphics, Rectangle bounds, string text, bool hovered)
    {
        var highContrast = SystemInformation.HighContrast;
        var fill = highContrast
            ? hovered ? SystemColors.Highlight : SystemColors.Control
            : hovered
                ? Theme.PanelHover
                : Theme.Panel;
        using var fillBrush = new SolidBrush(fill);
        using var font = Theme.UiFont(8.5f);
        Theme.FillUiRectangle(graphics, fillBrush, bounds);
        if (hovered || highContrast)
        {
            using var borderPen = new Pen(
                highContrast ? SystemColors.WindowText : Theme.ReadableUiColor(fill, Theme.BorderHover));
            Theme.DrawUiRectangle(graphics, borderPen, bounds);
        }
        TextRenderer.DrawText(
            graphics,
            text,
            font,
            bounds,
            highContrast
                ? hovered ? SystemColors.HighlightText : SystemColors.ControlText
                : Theme.ReadableText(fill, hovered ? Theme.Text : Theme.Muted),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
    }

    private void DrawHeaderIconButton(
        Graphics graphics,
        Rectangle bounds,
        SvgIconKind icon,
        bool hovered)
    {
        if (!graphics.IsVisible(bounds)) return;
        var allVisible = AreAllLayersVisible();
        var soloSelected = IsOnlyActiveTrackVisible() && (!allVisible || _soloVisibilityRequested);
        var selected = icon == SvgIconKind.AllLayersVisible ? allVisible && !soloSelected
            : icon == SvgIconKind.SoloLayerVisible && soloSelected;
        PaintHeaderIcon(graphics, bounds, icon, selected, hovered, hovered && MouseButtons == MouseButtons.Left);
    }

    private void PaintHeaderIcon(Graphics graphics, Rectangle bounds, SvgIconKind icon, bool selected, bool hovered, bool pressed)
    {
        var fill = DrawToolbarCapsule(graphics, bounds, selected, hovered, pressed);
        var iconSize = Math.Min(ScaleTimelineMetric(20), Math.Min(bounds.Width, bounds.Height));
        var iconBounds = new Rectangle(bounds.Left + (bounds.Width - iconSize) / 2,
            bounds.Top + (bounds.Height - iconSize) / 2, iconSize, iconSize);
        _headerIconCache.Draw(
            graphics,
            icon,
            iconBounds,
            SystemInformation.HighContrast
                ? selected ? SystemColors.HighlightText : SystemColors.ControlText
                : Theme.ReadableText(fill, selected || hovered ? Theme.Text : Theme.Muted));
    }

    private Color DrawToolbarCapsule(Graphics graphics, Rectangle bounds, bool selected, bool hovered)
        => DrawToolbarCapsule(graphics, bounds, selected, hovered, hovered && MouseButtons == MouseButtons.Left);

    private Color DrawToolbarCapsule(Graphics graphics, Rectangle bounds, bool selected, bool hovered, bool pressed)
    {
        var background = Theme.Panel;
        if (!selected && !hovered && !pressed) return background;
        var emphasis = selected ? Theme.IsLight ? 0.16f : 0.22f : 0.08f;
        if (pressed) emphasis += 0.04f;
        background = SystemInformation.HighContrast
            ? selected ? SystemColors.Highlight : SystemColors.Control
            : Theme.Mix(Theme.Panel, Theme.Text, Enabled ? emphasis : emphasis * 0.5f);
        var inset = Math.Max(1, ScaleTimelineMetric(1));
        var side = Math.Max(1, Math.Min(bounds.Width, bounds.Height) - inset * 2);
        var surface = new RectangleF(bounds.Left + (bounds.Width - side) / 2f,
            bounds.Top + (bounds.Height - side) / 2f, side, side);
        using var brush = new SolidBrush(background);
        using var path = new GraphicsPath();
        var diameter = Math.Min(side, 10f * DeviceDpi / 96f);
        if (SystemInformation.HighContrast) path.AddRectangle(surface);
        else
        {
            path.AddArc(surface.Left, surface.Top, diameter, diameter, 180, 90);
            path.AddArc(surface.Right - diameter, surface.Top, diameter, diameter, 270, 90);
            path.AddArc(surface.Right - diameter, surface.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(surface.Left, surface.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
        }
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.FillPath(brush, path);
        graphics.Restore(state);
        return background;
    }

    private sealed class SoloUnlockButton : Button
    {
        public SoloUnlockButton()
        {
            FlatStyle = FlatStyle.Flat;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            MouseEnter += (_, _) => Invalidate();
            MouseLeave += (_, _) => Invalidate();
            MouseCaptureChanged += (_, _) => Invalidate();
            GotFocus += (_, _) => Invalidate();
            LostFocus += (_, _) => Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Parent is not TimelineStrip timeline) return;
            using var background = new SolidBrush(Theme.Panel);
            e.Graphics.FillRectangle(background, e.ClipRectangle);
            var hovered = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
            var pressed = hovered && Capture && MouseButtons == MouseButtons.Left;
            timeline.PaintHeaderIcon(e.Graphics, ClientRectangle, SvgIconKind.SoloUnlockLayerVisible,
                selected: false, hovered, pressed);
            if (Focused && ShowFocusCues)
            {
                var inset = timeline.ScaleTimelineMetric(3);
                Theme.DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(ClientRectangle, -inset, -inset));
            }
        }
    }

    private bool _soloVisibilityRequested;

    private bool IsOnlyActiveTrackVisible()
    {
        var active = GetActiveTrackIndex();
        if (active < 0 || active >= TrackCount || IsTrackFolder(active)
            || IsSceneLightTrack(active) || IsSceneShotTrack(active) || !IsTrackVisible(active)) return false;
        for (var index = 0; index < TrackCount; index++)
        {
            if (index != active && !IsTrackFolder(index) && !IsSceneLightTrack(index)
                && !IsSceneShotTrack(index) && IsTrackVisible(index)) return false;
        }
        return true;
    }

    private void DrawMasterControlCell(Graphics graphics, Rectangle bounds, HeaderCommand command)
    {
        if (_hoveredHeaderCommand != command || bounds.Width <= 0 || bounds.Height <= 0) return;
        var highContrast = SystemInformation.HighContrast;
        using var fillBrush = new SolidBrush(highContrast ? SystemColors.Highlight : Theme.PanelHover);
        using var borderPen = new Pen(
            highContrast ? SystemColors.WindowText : Theme.ReadableUiColor(Theme.PanelHover, Theme.BorderHover));
        Theme.FillUiRectangle(graphics, fillBrush, bounds);
        Theme.DrawUiRectangle(graphics, borderPen, new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1));
    }

    private bool AreAllLayersVisible()
    {
        var drawingScene = DrawingScene();
        if (drawingScene is not null && drawingScene.LayerCount > 0)
        {
            var layersVisible = Enumerable.Range(0, drawingScene.LayerCount)
                .All(layer => layer < drawingScene.LayerVisible.Length && drawingScene.LayerVisible[layer]);
            var instancesVisible = _drawingObjectDefinition?.Instances.All(instance => instance.Visible) != false;
            return layersVisible && instancesVisible;
        }

        if (_sceneDefinition is null || _sceneDefinition.Layers.Count == 0) return false;
        return _sceneDefinition.Layers.All(layer => layer.Visible);
    }

    private bool AreAllLayersLocked()
    {
        var drawingScene = DrawingScene() ?? _sceneDefinition?.DrawingScene;
        return drawingScene is not null
            && drawingScene.LayerCount > 0
            && Enumerable.Range(0, drawingScene.LayerCount)
                .All(layer => layer < drawingScene.LayerLocked.Length && drawingScene.LayerLocked[layer]);
    }

    private bool AreAllLayersOutlined()
    {
        var drawingScene = DrawingScene();
        if (drawingScene is not null && drawingScene.LayerCount > 0)
        {
            return Enumerable.Range(0, drawingScene.LayerCount)
                .All(layer => layer < drawingScene.LayerOutline.Length && drawingScene.LayerOutline[layer]);
        }

        if (_sceneDefinition is null || _sceneDefinition.Layers.Count == 0) return false;
        return _sceneDefinition.Layers.All(layer => layer.Outline);
    }

    private static void DrawOutlineSwatch(Graphics graphics, Rectangle bounds, Color color, bool outlined)
    {
        var size = Math.Clamp(Math.Min(bounds.Width, bounds.Height) - 10, 7, 12);
        var swatch = new Rectangle(
            bounds.Left + (bounds.Width - size) / 2,
            bounds.Top + (bounds.Height - size) / 2,
            size,
            size);
        using var fill = new SolidBrush(color);
        using var edge = new Pen(color, outlined ? 1.6f : 1f);
        if (!outlined) graphics.FillRectangle(fill, swatch);
        graphics.DrawRectangle(edge, swatch.X, swatch.Y, swatch.Width, swatch.Height);
        if (!outlined)
        {
            using var inner = new Pen(Color.FromArgb(90, Color.Black));
            graphics.DrawRectangle(inner, swatch.X + 1, swatch.Y + 1, Math.Max(1, swatch.Width - 2), Math.Max(1, swatch.Height - 2));
        }
    }

    private readonly record struct TimelineLayout(
        int TrackLeft,
        int TrackRight,
        int RowTop,
        int RowBottom,
        int ScrollTop,
        int ContentBottom,
        Rectangle HeaderBounds,
        Rectangle GutterBounds,
        Rectangle RulerBounds,
        Rectangle GridBounds);

    private readonly record struct ScrollGeometry(
        Rectangle Bounds,
        Rectangle DecreaseButton,
        Rectangle IncreaseButton,
        Rectangle Track,
        Rectangle Thumb,
        int MaxValue);


    private readonly record struct HeaderLayoutKey(
        int ClientWidth,
        bool ShotFilterActive,
        int Dpi,
        bool OnionSkinAvailable,
        bool AutoKeyframeAvailable,
        bool MotionTrackAvailable,
        bool MotionTrackRangeVisible,
        string FrameWidthLabel,
        string FrameHeightLabel,
        string AutoKeyframeLabel,
        string OnionSkinLabel,
        string MotionTrackLabel,
        string PreviousLabel,
        string NextLabel);
}
