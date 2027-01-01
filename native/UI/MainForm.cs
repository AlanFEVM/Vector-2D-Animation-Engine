using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed record EditorRestartState
{
    public required VectorProject Project { get; init; }
    public string ProjectManifestPath { get; init; } = "";
    /// <summary>单文件 .v2d 容器路径；空字符串表示文件夹工程或尚未保存。</summary>
    public string ProjectPackagePath { get; init; } = "";
    public bool ProjectDirty { get; init; }
    public required int ActiveSceneIndex { get; init; }
    public required int ActiveDrawingObjectIndex { get; init; }
    public required WorkspaceView Workspace { get; init; }
    public required int Frame { get; init; }
    public required int[] SelectedObjects { get; init; }
    public MotionTrackRestartState? MotionTrack { get; init; }
    public required StageViewState StageView { get; init; }
    public required Rectangle WindowBounds { get; init; }
    public required FormWindowState WindowState { get; init; }
    public EditorRestartState[] InactiveProjects { get; init; } = [];
    public int ActiveProjectIndex { get; init; }
}

internal sealed class EditorRestartRequestedEventArgs(EditorRestartState state) : EventArgs
{
    public EditorRestartState State { get; } = state;
}

internal readonly record struct TimelineClipboardInstanceState(
    string InstanceId,
    string DrawingObjectId,
    InstanceFrameState State);

internal sealed record TimelineClipboardCell(
    int TrackOffset,
    int FrameOffset,
    int SourceLayer,
    int SourceFrame,
    TimelineKeyframeKind Kind,
    IReadOnlyDictionary<string, InstanceFrameState> InstanceStates,
    SceneLightKind? LightKind = null,
    SceneLightSettings? LightSettings = null,
    bool IsCamera = false,
    SceneShotSettings? CameraSettings = null)
{
    public IReadOnlyList<TimelineClipboardInstanceState> InstanceStateEntries { get; init; } = [];
}

internal sealed class TimelineFrameClipboard
{
    public required TimelineClipboardCell[] Cells { get; init; }
    public VectorScene? DrawingSource { get; init; }
}

internal readonly record struct PerformanceRateSample(
    bool HasRenderRate,
    double RenderFps,
    bool HasUpdateRate,
    double UpdatesPerSecond);

internal readonly record struct PenAnchorSnapResult(
    PointF Point,
    bool ObjectSnapped,
    bool AlignX,
    bool AlignY);

internal readonly record struct LineEndpointSnapCandidate(int ObjectIndex, PointF Point);

internal readonly record struct TimelineBlankKeyframeRangePlan(int[] ExtensionFrames, int BlankFrame);

internal sealed partial class MainForm : Form, IMessageFilter
{
    private sealed class MenuBarRenderer : ToolStripProfessionalRenderer
    {
        public MenuBarRenderer() => RoundedEdges = false;

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var background = new SolidBrush(Theme.App);
            e.Graphics.FillRectangle(background, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || !e.Item.Selected && !e.Item.Pressed) return;
            var bounds = new Rectangle(Point.Empty, e.Item.Size);
            bounds.Inflate(-2, -4);
            using var background = new SolidBrush(SystemInformation.HighContrast
                ? SystemColors.Highlight : Theme.Mix(Theme.App, Theme.Text, e.Item.Pressed ? 0.09f : 0.055f));
            Theme.FillUiRectangle(e.Graphics, background, bounds);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = SystemInformation.HighContrast
                ? !e.Item.Enabled ? SystemColors.GrayText
                    : e.Item.Selected || e.Item.Pressed ? SystemColors.HighlightText : SystemColors.MenuText
                : !e.Item.Enabled ? Theme.DisabledText : Theme.ReadableText(Theme.App,
                    e.Item.Selected || e.Item.Pressed ? Theme.Text : Theme.SecondaryText);
            base.OnRenderItemText(e);
        }
    }

    [Flags]
    private enum DeferredPresentationRefresh
    {
        None = 0,
        Inspector = 1 << 0,
        PenOverlay = 1 << 1,
        TransformOverlay = 1 << 2,
        GradientOverlay = 1 << 3,
        FillEdgeBezierOverlay = 1 << 4,
        Hierarchy = 1 << 5,
        Overlays = PenOverlay | TransformOverlay | GradientOverlay | FillEdgeBezierOverlay,
        All = Inspector | Overlays
    }

    private const int ResizeGripSize = 7;
    private const int WsCaption = 0x00C00000;
    private const int WsThickFrame = 0x00040000;
    private const int WsSysMenu = 0x00080000;
    private const int WsMinimizeBox = 0x00020000;
    private const int WsMaximizeBox = 0x00010000;
    private const int WmNcCalcSize = 0x0083;
    private const int WmNcHitTest = 0x0084;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int WmDisplayChange = 0x007E;
    private const int WmSettingChange = 0x001A;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int HtClient = 1;
    private const int HtCaption = 2;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;
    private const int VkMenu = 0x12;
    private const int VkShift = 0x10;
    private const double TargetUps = 300.0;
    private const double MetricsRefreshSeconds = 1.0;
    private const double MaxFrameSeconds = 0.1;
    private const int IdleTimerIntervalMs = 250;
    private const int PlaybackTimerIntervalMs = 8;
    private const float EndpointConnectionToleranceUnits = 1.25f;
    private const float LineEndpointSnapRadiusPixels = 32f;
    private const float LineEndpointEditSnapRadiusPixels = 8f;
    private const float EndpointConnectionTolerancePixels = 5f;
    private const int MaxUndoSnapshots = 32;
    private const long MaxUndoSnapshotBytes = 128L * 1024 * 1024;
    private const float PasteOffsetUnits = 96f;
    private const float FreehandSampleSpacingPixels = 1.25f;
    /// <summary>
    /// Time constant for the simulated pressure speed channel. A single pointer-event
    /// interval is far too noisy to drive stroke width and makes the width step at every
    /// event boundary, which reads as a wave along long continuous strokes.
    /// </summary>
    private const float FreehandSpeedSmoothingSeconds = 0.06f;
    private const int MaxFreehandPreviewPoints = 256;
    private const int MaxStampBrushPreviewPoints = 96;
    private const int MaxInteractiveLineMergeCandidates = 64;
    private const int MaxInteractiveLineMergeSceneObjects = 512;
    private const double ShapeGradientPreviewIntervalMilliseconds = 33;
    private const int VaultDrawerExpandedWidth = 306;
    private const double VaultDrawerAnimationMilliseconds = 160;
    private const int InspectorPanelExpandedWidth = 372 + InspectorRailWidth;
    /// <summary>
    /// Height the timeline opens at: 108 px of chrome (64 header + 28 ruler + 16 scroll bar) plus six
    /// layer rows at 21 px. Four rows was too few to read a scene, and the old value was also spent
    /// as device pixels while the chrome scales with DPI, so high-DPI screens lost rows outright.
    /// </summary>
    private const int TimelinePanelDefaultHeight = 234;
    private const double WorkspacePanelAnimationMilliseconds = 180;

    private VectorProject _project = VectorProject.CreateEmpty();
    private string _projectManifestPath = "";
    /// <summary>
    /// 单文件工程（.v2d）容器的用户可见路径；空字符串表示当前工程来自传统文件夹或尚未保存。
    /// 保存到容器时 _projectManifestPath 指向 LocalAppData 下的托管工作区清单，
    /// 用户提示、另存为与重启状态以本字段为准。
    /// </summary>
    private string _projectPackagePath = "";
    private bool _projectDirty;
    private ApplicationSettings _applicationSettings = ApplicationSettingsStore.Load();
    private VectorScene _scene;
    private readonly Icon _applicationIcon = new(typeof(MainForm), "Application.ico");
    private VectorScene _sceneEditStage = new();
    private readonly VectorScene.CompositionCurveCache _editorCurves = new();
    private readonly VectorScene _drawingObjectUnderlayStage = new();
    private readonly VectorScene _onionSkinStage = new();
    private readonly VectorScene _sceneOnionSkinStage = new();
    private readonly VectorScene _dragPreviewStage = new();
    private readonly VectorScene _brushAreaPreviewStage = new();
    private readonly VectorScene _shapeGradientBrushPreviewStage = new();
    private SceneCompositionResult _sceneCompositionResult = SceneCompositionResult.Empty;
    private readonly Dictionary<string, SceneDimension> _sceneViewDimensions = new(StringComparer.Ordinal);
    private bool _sceneCompositionCacheValid;
    private bool _lastSceneCompositionReused;
    private SceneDefinition? _sceneCompositionCacheScene;
    private int _sceneCompositionCacheFrame = -1;
    private decimal _sceneCompositionCacheFps;
    private (long Geometry, long Summary, long ActiveContent, long Presentation) _sceneCompositionDirectRevisions;
    private (VectorScene Scene, long Geometry, long Summary, long ActiveContent, long Presentation)[] _sceneCompositionMaskRevisions = [];
    private (VectorScene Scene, long GeometryRevision, long SummaryRevision)[] _sceneCompositionSourceRevisions = [];
    private SceneCompositionResult _drawingObjectUnderlayResult = SceneCompositionResult.Empty;
    private readonly StageControl _stage;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = IdleTimerIntervalMs };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Stopwatch _metricsClock = Stopwatch.StartNew();
    private FixedStepBatcher _updateBatcher = new(TargetUps);
    private readonly DrawSettings _drawSettings = new();
    private readonly Dictionary<ToolMode, Button> _toolButtons = new();
    private bool? _lastDrawingToolsBlocked;
    private readonly ToolMode[] _shapeTools = [ToolMode.Rectangle, ToolMode.Ellipse, ToolMode.Triangle, ToolMode.Polygon, ToolMode.Star];
    private readonly ToolMode[] _lineTools = [ToolMode.Line, ToolMode.Pen, ToolMode.SimplePen, ToolMode.Pencil];
    private readonly ToolMode[] _brushTools = [ToolMode.Brush, ToolMode.PressureBrush, ToolMode.MixingBrush];
    private readonly ToolPairGroup _selectionToolGroup = new([ToolMode.ObjectSelect, ToolMode.Select]);
    private readonly ToolPairGroup _lassoToolGroup = new([ToolMode.PolygonLasso, ToolMode.FreehandLasso]);
    private readonly ToolPairGroup _transformToolGroup = new([ToolMode.Transform, ToolMode.Transform3D, ToolMode.Distort, ToolMode.Gradient]);
    private readonly ToolPairGroup _paintToolGroup = new([ToolMode.Fill, ToolMode.InkBottle]);
    private readonly Dictionary<ToolMode, Button> _shapeFlyoutButtons = new();
    private readonly Dictionary<ToolMode, Button> _lineFlyoutButtons = new();
    private readonly Dictionary<ToolMode, Button> _brushFlyoutButtons = new();
    private readonly System.Windows.Forms.Timer _shapeFlyoutHideTimer = new();
    private readonly System.Windows.Forms.Timer _lineFlyoutHideTimer = new();
    private readonly System.Windows.Forms.Timer _brushFlyoutHideTimer = new();
    private readonly System.Windows.Forms.Timer _vaultDrawerTimer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _workspacePanelAnimationTimer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _lineDragPreviewTimer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _instanceAppearancePreviewTimer = new() { Interval = 16 };
    private DateTime _shapeFlyoutHideAtUtc;
    private DateTime _lineFlyoutHideAtUtc;
    private DateTime _brushFlyoutHideAtUtc;
    private readonly Dictionary<string, Button> _drawingObjectTabButtons = new();
    private Button? _activeDrawingObjectTabButton;
    private SvgIconButton? _addDrawingObjectTabButton;
    private IReadOnlyList<SceneDefinition> _scenes => _project.Scenes;
    private IReadOnlyList<DrawingObjectDefinition> _drawingObjects => _project.DrawingObjects;
    private readonly AnimatedToolTip _toolTip = new();
    private readonly WorkspaceTabs _workspaceTabs = new();
    private readonly ProjectTabs _projectTabStrip = new();
    private readonly Panel _workspaceHeader = new();
    private readonly Panel _drawingObjectRow = new();
    private readonly FlowLayoutPanel _drawingObjectTabs = new();
    private readonly DrawSnappingStrip _drawSnappingStrip;
    private readonly TimelineStrip _timeline;
    private Size _timelinePanelMinimumSize;
    private TimelineFrameClipboard? _timelineClipboard;
    private readonly StatusStrip _statusBar = new();
    private readonly ToolStripStatusLabel _renderFpsStatus = StatusLabel("Render FPS --");
    private readonly ToolStripStatusLabel _animationFpsStatus = StatusLabel("UPS --/300  Animation FPS 30");
    private readonly ToolStripStatusLabel _drawStatus = StatusLabel("Draw 0");
    private readonly ToolStripStatusLabel _zoomStatus = StatusLabel("Zoom 100%");
    private readonly ToolStripControlHost _timelineFrameStatus = CreateTimelineFrameStatus();
    /// <summary>
    /// The Draw counter is a development diagnostic rather than authoring information,
    /// so it is hidden unless the V2D_STATUS_DEBUG environment variable opts in.
    /// </summary>
    private static readonly bool DrawStatusDiagnosticsEnabled =
        Environment.GetEnvironmentVariable("V2D_STATUS_DEBUG") == "1";
    /// <summary>
    /// Developer-only commands such as saving a folder project stay out of the shipping menu
    /// unless V2D_DEV_TOOLS opts in, matching the other environment-based diagnostics switches.
    /// </summary>
    private static readonly bool DevelopmentMenuEnabled =
        Environment.GetEnvironmentVariable("V2D_DEV_TOOLS") == "1";
    private Panel? _topBar;
    private Label? _topPlaybackFpsLabel;
    private readonly SvgIconButton _renderPreviewButton = new(SvgIconKind.TimelinePlay)
    {
        IsHeaderAction = true, LogicalIconSize = 20, AccessibleName = "Render preview"
    };
    private WindowChromeButton? _settingsWindowButton;
    private WindowChromeButton? _minimizeWindowButton;
    private WindowChromeButton? _maximizeButton;
    private WindowChromeButton? _closeWindowButton;
    private TextBox? _projectTitleEditor;
    private bool _editingProjectTitle;
    private SvgIconButton? _propertiesPanelButton;
    private SvgIconButton? _timelinePanelButton;
    private readonly PlaybackSettingsPanel _playbackSettings = new();
    private readonly ModernNumericUpDown _topPlaybackFps = new()
    {
        Minimum = 1,
        Maximum = 120,
        Value = 30,
        DecimalPlaces = 1,
        Increment = 0.1m,
        UseSecondaryText = true,
        GroupedAppearance = true,
        WheelAdjustsHoveredDigit = true,
        Suffix = "fps",
        Width = 88,
        Height = Theme.ControlHeightCompact,
        AccessibleName = "Animation frame rate in frames per second"
    };
    private bool _updatingTopPlaybackFps;
    private bool _syncingProjectPlaybackSettings;
    private bool _syncingEraserOptions;
    private readonly DrawSettingsPanel _drawSettingsPanel;
    private readonly ShapeSettingsPanel _shapeSettingsPanel;
    private readonly FlowLayoutPanel _eraserOptionsStrip = new();
    private readonly CheckBox _eraseStrokeOption = EraserTargetOption("Stroke", "Erase stroke geometry");
    private readonly CheckBox _eraseFillOption = EraserTargetOption("Fill", "Erase fill geometry");
    private readonly BrushTipPanel _brushTipPanel = new();
    private readonly MixingBrushSettingsPanel _mixingBrushSettingsPanel = new();
    private readonly TextSettingsPanel _textSettingsPanel = new();
    private readonly MaterialEditorPanel _materialEditor = new();
    private readonly DrawingObjectInstancePanel _drawingObjectInstancePanel = new();
    private readonly HierarchyPanel _hierarchyPanel = new();
    private HierarchyWindow? _hierarchyWindow;
    private readonly SceneEditorPanel _sceneEditorPanel = new();
    private readonly Button _sceneDimensionButton = new()
    {
        Text = "2D",
        Width = 44,
        Height = 28,
        AccessibleName = "Scene view",
        AccessibleDescription = "Current scene view is 2D. Activate to switch to 3D"
    };
    private readonly Button _sceneProjectionButton = new()
    {
        Text = "Orthographic",
        Width = 92,
        Height = 28,
        Visible = false,
        Enabled = false,
        AccessibleName = "Camera projection",
        AccessibleDescription = "Current camera projection is orthographic. Activate to switch to perspective"
    };
    private readonly LibraryVaultPanel _libraryVaultPanel = new();
    private readonly AnimatedContextMenuStrip _stageContextMenu = new();
    private readonly AnimatedContextMenuStrip _mainMenu = new();
    private readonly MenuStrip _menuBar = new();
    private Label? _applicationMark;
    private bool _layingOutTopBar;
    private readonly ToolStripMenuItem _deleteNestedInstanceMenuItem = new("Delete");
    private readonly ToolStripMenuItem _breakApartMenuItem = new("Break Apart");
    private readonly ToolStripMenuItem _groupSelectionMenuItem = new("Group") { Tag = ShortcutCommandIds.Group };
    private readonly ToolStripMenuItem _convertToSymbolMenuItem = new("Convert to Symbol")
    {
        Tag = ShortcutCommandIds.ConvertToSymbol
    };
    private readonly ToolStripMenuItem _lineGroupMenuItem = new("Line");
    private readonly ToolStripMenuItem _transformGroupMenuItem = new("Transform");
    private readonly ToolStripMenuItem _flipHorizontalMenuItem = new("Flip Horizontal");
    private readonly ToolStripMenuItem _flipVerticalMenuItem = new("Flip Vertical");
    private readonly ToolStripMenuItem _fitBitmapToCanvasMenuItem = new("Fit Bitmap to Canvas");
    private readonly ToolStripMenuItem _bringForwardMenuItem = new("Bring Forward")
    {
        Tag = ShortcutCommandIds.BringForward
    };
    private readonly ToolStripMenuItem _sendBackwardMenuItem = new("Send Backward")
    {
        Tag = ShortcutCommandIds.SendBackward
    };
    private readonly ToolStripMenuItem _convertLineToFillMenuItem = new("Convert Line to Fill");
    private readonly ToolStripMenuItem _mergeAndSimplifyLinesMenuItem = new("Merge and Simplify Lines");
    private readonly ToolStripMenuItem _symbolGroupMenuItem = new("Symbol");
    private readonly ToolStripMenuItem _exportSymbolSvgMenuItem = new("Export Symbol as SVG");
    private readonly ToolStripMenuItem _exportSymbolFileMenuItem = new("Export Symbol File");
    private readonly ToolStripMenuItem _importSymbolFileMenuItem = new("Import Symbol File");
    private readonly Panel _inspectorHost = new();
    private readonly LayerBlendModePanel _layerBlendModePanel = new();
    private readonly ThemedScrollPanel _basicInspectorPage = new() { IsInspectorPage = true };
    private readonly TweenCurveEditorPanel _tweenCurveEditorPanel = new();
    private readonly SelectionSummaryPanel _objectInspector = new();
    private readonly ThemedScrollPanel _sceneEditPage = new() { IsInspectorPage = true };
    private readonly FlowLayoutPanel _toolPalette = new();
    private const int StageActionRowLogicalHeight = 36;
    private const int StageActionRowBottomPadding = 2;
    private readonly Panel _stageMetrics = new();
    private SvgIconButton? _shapeToolButton;
    private FlowLayoutPanel? _shapeToolFlyout;
    private SvgIconButton? _lineToolButton;
    private FlowLayoutPanel? _lineToolFlyout;
    private SvgIconButton? _brushToolButton;
    private FlowLayoutPanel? _brushToolFlyout;
    private Panel? _vaultDrawer;
    private SvgIconButton? _vaultButton;
    private ToolMode _tool = ToolMode.ObjectSelect;
    private ToolMode _activeShapeTool = ToolMode.Rectangle;
    private ToolMode _activeLineTool = ToolMode.Line;
    private ToolMode _activeBrushTool = ToolMode.Brush;
    private BrushShape _brushShape = BrushShape.CreateTraditionalBrush();
    private bool _playing;
    private int _frame;
    private int _selectedObject = -1;
    private DrawingElementHit _selectedElement = DrawingElementHit.None;
    private readonly List<DrawingElementHit> _selectedElements = new();
    private readonly List<int> _selectedObjects = new();
    private string _selectedSceneInstanceId = "";
    private readonly HashSet<string> _selectedSceneInstanceIds = new(StringComparer.Ordinal);
    private int[] _selectedSceneInstanceObjectIndices = [];
    private bool _sceneInstanceMoveActive;
    private bool _sceneInstancePreviewDirty;
    private readonly Dictionary<string, SceneInstanceTransformPreview> _sceneInstanceTransformPreviews = new(StringComparer.Ordinal);
    private readonly HashSet<(string LayerId, int Frame)> _sceneInstanceTimelineEnsuredKeys = [];
    private readonly HashSet<int> _sceneInstanceTimelineEditedFrames = [];
    private bool _sceneInstanceTimelineDirty;
    private string _dragPreviewDrawingObjectId = "";
    private PointF _dragPreviewPosition;
    // Imported-file drops (image / external SVG) preview a throwaway clone of the pending
    // object. The key identifies the file being dragged so the clone is rebuilt only when
    // the hovered file changes, not on every DragOver sample.
    private string _dragPreviewImportedKey = "";
    private VectorScene? _dragPreviewImportedScene;
    private readonly Dictionary<int, PointF> _selectedMoveStarts = new();
    private readonly Dictionary<int, PointF> _selectedCurveStarts = new();
    private readonly Dictionary<int, PointF> _selectedCurve2Starts = new();
    private readonly Dictionary<int, (PointF Start, PointF End)> _selectedGradientStarts = new();
    private readonly List<LineEndpointEditStart> _lineEndpointEditStarts = new();
    private readonly List<FillBoundaryLineLink> _fillBoundaryLineLinks = new();
    private readonly List<SharedBoundaryIntersection> _lineEndpointFillIntersections = new();
    private readonly Dictionary<(int X, int Y), List<LineEndpointSnapCandidate>> _lineEndpointSnapBuckets = new();
    private readonly Stack<DrawingUndoEntry> _undoStack = new();
    private readonly Stack<SceneTimelineUndoEntry> _sceneTimelineUndoStack = new();
    private OnionSkinRangeEditSession? _onionSkinRangeEditSession;
    private SceneOnionSkinRangeEditSession? _sceneOnionSkinRangeEditSession;
    private TweenCurveEditSession? _tweenCurveEditSession;
    private readonly List<ClipboardObject> _clipboardObjects = new();
    private readonly List<ClipboardDrawingObjectInstance> _clipboardDrawingObjectInstances = new();
    private readonly StageTextBox _textEditor = new()
    {
        Visible = false,
        BackColor = Color.White,
        ForeColor = Color.Black,
        BorderStyle = BorderStyle.None,
        Multiline = true,
        AcceptsTab = false,
        DetectUrls = false,
        ScrollBars = RichTextBoxScrollBars.None,
        WordWrap = true,
        HideSelection = false,
        ShortcutsEnabled = true,
        MaxLength = TextGeometry.MaximumContentCharacters,
        AccessibleName = "Text editor"
    };
    private VectorScene? _textEditScene;
    private TextObjectData? _textEditData;
    private int _textEditObject = -1;
    private int _textEditLayer = -1;
    private DrawingStackKey? _textEditStackKey;
    private PointF _textEditCenter;
    private PointF? _textEditTopLeft;
    private float _textEditScaleX = 1f;
    private float _textEditScaleY = 1f;
    private Color _textEditColor = Color.White;
    private Font? _textEditorOwnedFont;
    private bool _updatingTextEditor;
    private readonly List<PointF> _freehandSamples = new(1024);
    private readonly List<PressureBrushSample> _pressureBrushSamples = new(1024);
    private MixingBrushRegionAccumulator? _mixingBrushRegionAccumulator;
    private int _mixingBrushLayer = -1;
    private int _mixingBrushFrame = -1;
    private readonly List<PressureBrushPoint> _brushAreaPressureProfile = new(512);
    private readonly List<float> _brushAreaPressureDistances = new(512);
    private int _brushAreaPreviewSampleCount;
    private long _shapeGradientPreviewUpdatedAt;
    private bool _brushColorPaletteActive;
    private Color[] _brushColorPaletteColors = [];
    private Point _brushColorPaletteCenter;
    private int _brushColorPaletteHoverIndex = -1;
    private PointF[][] _fillHoverPreviewContours = [];
    private VectorScene? _fillHoverPreviewScene;
    private long _fillHoverPreviewRevision = -1;
    private int _fillHoverPreviewFrame = -1;
    private Point? _lastMouse;
    private Point? _startScreen;
    private PointF? _startWorld;
    private PointF? _selectedStart;
    private PointF? _curveControlStart;
    private PointF? _curveControl2Start;
    private PathBezierSegmentPart? _freehandBezierEditStart;
    private int _freehandBezierEditObject = -1;
    private int _freehandBezierEditSegment = -1;
    private PointF? _resizeStartCenter;
    private SizeF? _resizeStartSize;
    private float _resizeStartAngle;
    private TextObjectData? _textAreaResizeStartData;
    private EditHandleKind _activeHandle = EditHandleKind.None;
    private TransformHandleKind _activeTransformHandle = TransformHandleKind.None;
    private DistortEnvelope _distortStartEnvelope;
    private DistortEnvelope _distortCurrentEnvelope;
    private TransformOverlayFrame _distortSourceFrame;
    private DistortHandleRef _activeDistortVisualHandle;
    private bool _distortVisualHandleActive;
    private bool _distortReplaceExistingWarp;
    private VectorScene? _distortPreviewScene;
    private readonly Dictionary<int, DistortWarp[]> _distortPreviewBaseStacks = new();
    private readonly HashSet<int> _distortPreviewReplaceLast = [];
    private bool _distortPreviewChanged;
    private RectangleF _transformCurrentBounds = RectangleF.Empty;
    private PointF _transformPivot;
    private PointF? _transformFocus;
    private VectorScene.TransformSession? _drawingTransformSession;
    private TransformOverlayFrame _drawingTransformStartFrame;
    private RectangleF _drawingTransformStartBounds = RectangleF.Empty;
    private PointF _drawingTransformStartPointer;
    private PointF? _drawingTransformStartFocus;
    private float _drawingTransformAccumulatedAngle;

    // Rotation is presented as a rigid body turn: the transform box captured at pointer-down is
    // rotated by the same accumulated angle as the geometry instead of being re-derived from the
    // rotated bounds on every move. Recomputing the frame each move made the box (and therefore
    // the pivot and handle positions) jitter, so the fingers/cursor could not track the handle.
    private bool _transformFrameFrozenForRotation;
    private TransformOverlayFrame _transformFrozenFrame;
    private PointF _transformFrozenPivot;
    private PointF? _transformFrozenFocus;
    private TransformOverlayFrame _retainedTransformFrame;
    private InstanceAppearanceEditSession? _instanceAppearanceEditSession;
    private bool _instanceAppearancePreviewPending;
    private GradientHandleKind _gradientHandle = GradientHandleKind.None;
    private int _gradientStopIndex = -1;
    private VectorSceneSnapshot? _gradientEditSnapshot;
    private bool _gradientEditChanged;
    private FillEdgeBezierArmedSession? _fillEdgeBezierArmedSession;
    private FillEdgeBezierEditSession? _fillEdgeBezierEditSession;
    private int _fillEdgeBezierArmGeneration;
    private LineBranchDragSession? _lineBranchDragSession;
    private ArcDragSession? _arcDragSession;
    private CornerDragSession? _cornerDragSession;
    private int _fillEdgeBezierActivePartIndex = -1;
    private int _fillEdgeBezierActivePieceIndex = -1;
    private (int ObjectIndex, int PartIndex)? _fillEdgePreSelect;
    private (int ObjectIndex, int PartIndex, PointF Start, PointF Control1, PointF Control2, PointF End, PointF PointerStart, VectorSceneSnapshot Snapshot)? _fillEdgeNoUiArc;
    private bool _fillEdgeSuppressOverlay;
    private (int ObjectIndex, int PartIndex)? _fillEdgeDetachPending;
    private (int NewObjectIndex, PointF LastWorld, VectorSceneSnapshot Snapshot)? _fillEdgeDetachMoving;
    private FillBezierSegmentPiece[] _fillEdgeBezierOverlayPieces = [];
    private FillEdgeBezierOverlaySegment[] _fillEdgeBezierOverlaySegments = [];
    private int _fillEdgeBezierOverlayBaseObject = -1;
    private PointF _fillEdgeBezierOverlayBasePosition;
    private PointF _transformLastPointer;
    private float _transformLastAngle;
    private bool _geometryDirty;
    private double _renderFps;
    private double _updatesPerSecond;
    private bool _hasRenderRateSample;
    private bool _hasUpdateRateSample;
    private double _playbackAccumulator;
    private double _shotPlaybackSecondsIntoFrame;
    private bool _playbackWarmupPending;
    private int _updatesThisSample;
    private int _rendersThisSample;
    private bool _syncingFrame;
    private bool _viewPanning;
    private bool _viewZooming;
    private bool _viewOrbiting;
    private bool _viewReferencePanning;
    private bool _viewReferenceZooming;
    private bool _spacePanKeyDown;
    private bool _spacePanHeld;
    private bool _spacePanPointerActive;
    private bool _altKeyDown;
    private bool _altEyedropperHeld;
    private bool _altEyedropperFilterAttached;
    private bool _eyedropperSamplesGradient;
    private bool _marqueeSelecting;
    private bool _marqueeSelectionCancellationPending;
    private bool _detachedSelectionForMove;
    private bool _pointerHitWasAlreadySelected;
    private bool _selectionWasEmptyOnPointerDown;
    private bool _forceMarqueeOnPointerDown;
    private bool _additiveSelection;
    private DrawingElementHit _pendingClickSelection = DrawingElementHit.None;
    private Point? _marqueeStart;
    private int[] _marqueeSelectionBase = [];
    private string[] _marqueeInstanceSelectionBase = [];
    private Point? _freehandLastScreen;
    private PointF? _penStartWorld;
    private PointF? _penEndWorld;
    private PointF? _penControlWorld;
    private Point? _penEndpointScreen;
    private bool _penSegmentDragging;
    private PointF? _traditionalPenFirstAnchor;
    private PointF? _traditionalPenCurrentAnchor;
    private PointF? _traditionalPenOutgoingHandle;
    private PointF? _traditionalPenPendingAnchor;
    private PointF? _traditionalPenIncomingHandle;
    private PointF? _traditionalPenPendingOutgoingHandle;
    private PointF? _traditionalPenLockedIncomingHandle;
    private Point? _traditionalPenPointerDownScreen;
    private bool _traditionalPenPointerDown;
    private bool _traditionalPenClosing;
    private bool _traditionalPenAnchorEditing;
    private bool _traditionalPenAnchorEditTracksCurrent;
    private int _traditionalPenAnchorEditObject = -1;
    private bool _traditionalPenAnchorEditStartEndpoint;
    private PointF _traditionalPenAnchorEditOriginalCurrent;
    private PointF? _traditionalPenAnchorEditOriginalOutgoing;
    private int _traditionalPenSegmentCount;
    private PointF? _pendingLineDragWorld;
    private PointF? _pendingFillEdgeBezierWorld;
    private PointF? _pendingDrawingTransformWorld;
    private Point? _pendingHoverScreen;
    private bool _pendingFreehandPreview;
    private DeferredPresentationRefresh _pendingPresentationRefresh;
    private bool _pendingInspectorRefreshLineEndpointStyles;
    private int _presentationRefreshGeneration;
    private int _postedPresentationRefreshGeneration = -1;
    private int _frameWorkGeneration;
    private int _postedFrameWorkGeneration = -1;
    private RectangleF _lineEndpointSnapCacheBounds;
    private float _lineEndpointSnapBucketSize;
    private int _lineEndpointSnapCacheLayer = -1;
    private bool _linkedFillBoundaryPreviewDirty;
    private bool _independentMarqueeStrokeMove;
    private VectorScene? _penAnchorCacheScene;
    private long _penAnchorCacheGeometryRevision = -1;
    private int _penAnchorCacheLayer = -1;
    private int _penAnchorCacheFrame = -1;
    private PointF[] _penAnchorCache = [];
    private ShapeKind _lastSettingsShape = ShapeKind.Rectangle;
    private int _activeSceneIndex;
    private int _activeDrawingObjectIndex;
    private bool _undoCapturedForPointerEdit;
    private VectorSceneSnapshot? _pointerUndoSnapshot;
    private VectorSceneSnapshot? _pointerUndoSnapshotWithSharedGeometry;
    private bool _pointerTopologyQueriesInvalidated;
    private bool _freehandDrawing;
    private bool _freehandBrushStroke;
    private bool _freehandPressureBrush;
    private bool _freehandMixingBrush;
    private bool _freehandErasing;
    private uint? _tabletPressurePointerId;
    private float _tabletPressureLastValue = float.NaN;
    private long _freehandStartedTimestamp;
    private long _freehandLastSampleTimestamp;
    private float _freehandSmoothedSpeed = float.NaN;
    private bool _vaultDrawerOpen;
    private int _vaultDrawerVisibleWidth;
    private Rectangle? _vaultDrawerAppliedClip;
    private int _vaultDrawerAnimationFromWidth;
    private int _vaultDrawerAnimationToWidth;
    private long _vaultDrawerAnimationStartedTimestamp;
    private double _vaultDrawerAnimationDurationMilliseconds = VaultDrawerAnimationMilliseconds;
    private bool _inspectorPanelOpen = true;
    private bool _timelinePanelOpen = true;
    private int _timelinePanelPreferredHeight = TimelinePanelDefaultHeight;
    private int _timelinePanelExpandedHeight = TimelinePanelDefaultHeight;
    private int _vaultDrawerExpandedWidth = VaultDrawerExpandedWidth;
    private int _inspectorPanelExpandedWidth = InspectorPanelExpandedWidth;
    private int _inspectorPanelAnimationFromWidth = InspectorPanelExpandedWidth;
    private int _inspectorPanelAnimationToWidth = InspectorPanelExpandedWidth;
    private int _timelinePanelAnimationFromHeight = TimelinePanelDefaultHeight;
    private int _timelinePanelAnimationToHeight = TimelinePanelDefaultHeight;
    private long _workspacePanelAnimationStartedTimestamp;
    private double _workspacePanelAnimationDurationMilliseconds = WorkspacePanelAnimationMilliseconds;
    private Color _freehandColor = Color.White;
    private float _freehandStrokeUnits;
    private int _freehandPencilSmoothing;
    private float _freehandPencilWorldPerPixel;
    private float _standardStrokeWidthPoints = 2;
    private float _pencilStrokeWidthPoints = 2;
    private float _brushStrokeWidthPoints = 8;
    private float _eraserStrokeWidthPoints = 8;
    private MaterialEditSession? _materialEditSession;
    private MarqueeMaterializationSession? _marqueeMaterializationSession;
    private bool _fillMergePendingAfterMaterialEdit;
    private bool _lineMergePendingAfterMaterialEdit;
    private Point _stageContextMenuLocation;
    private int _stageContextMenuLineObject = -1;
    private string _stageContextMenuNestedInstanceId = "";
    private int[] _stageContextMenuBreakApartObjects = [];
    private string[] _stageContextMenuBreakApartInstances = [];
    private readonly bool _restoredSession;
    private bool _restartRequested;
    private bool _lineEndpointFillIntersectionsCaptured;
    private bool _fillBoundaryLineLinksCaptured;

    private readonly record struct LineEndpointEditStart(
        int ObjectIndex,
        bool StartEndpoint,
        PointF OriginalEndpoint,
        PointF OppositeEndpoint,
        SplitLineCornerGeometry Geometry);

    private readonly record struct DrawingStackKey(long Order, double SubOrder);

    private sealed record DrawingUndoEntry(
        VectorSceneSnapshot Snapshot,
        DrawingObjectDefinition? DrawingObject = null,
        DrawingObjectInstanceDefinition[]? InstanceSnapshot = null,
        DrawingObjectSnapPointDefinition[]? SnapPointSnapshot = null,
        int? PlayheadFrame = null,
        TimelineSelectionSnapshot? TimelineSelection = null,
        string? DrawingObjectName = null,
        string? CreatedDrawingObjectId = null,
        long MemoryBytes = 0,
        MarqueeMaterializationSession? MarqueeSession = null,
        VectorSceneSnapshot? MarqueeSnapshot = null,
        IEditableSnapPointOwner? SnapPointOwner = null)
    {
        public string[] CreatedDrawingObjectIds { get; init; } = [];
    }

    private sealed record SceneTimelineUndoEntry(
        SceneDefinition Scene,
        AnimationTimelineSnapshot? Snapshot,
        SceneLayerSnapshot? LayerSnapshot = null,
        DrawingObjectInstanceDefinition[]? InstanceSnapshot = null,
        int? PlayheadFrame = null,
        TimelineSelectionSnapshot? TimelineSelection = null,
        string? CreatedDrawingObjectId = null,
        SceneLightDefinition[]? LightSnapshot = null,
        string? SelectedLightId = null,
        SceneOnionSkinState? OnionSkinState = null,
        SceneShotSnapshot[]? ShotSnapshot = null)
    {
        public string[] CreatedDrawingObjectIds { get; init; } = [];
        public Dictionary<string, InstanceFrameEdit>? InstanceEdits { get; init; }
    }

    private sealed class OnionSkinRangeEditSession
    {
        public required VectorScene Scene { get; init; }
        public required VectorSceneSnapshot Snapshot { get; init; }
        public bool Changed { get; set; }
    }

    private sealed class SceneOnionSkinRangeEditSession
    {
        public required SceneDefinition Scene { get; init; }
        public required SceneOnionSkinState Snapshot { get; init; }
        public bool Changed { get; set; }
    }

    private sealed class TweenCurveEditSession
    {
        public required TweenCurveEditTarget Target { get; init; }
        public required TimelineSelectionSnapshot TimelineSelection { get; init; }
        public VectorSceneSnapshot? DrawingSnapshot { get; init; }
        public SceneLayerSnapshot? SceneLayerSnapshot { get; init; }
        public AnimationTimelineSnapshot? SceneTimelineSnapshot { get; init; }
        public DrawingObjectInstanceDefinition[]? InstanceSnapshot { get; init; }
        public SceneLightDefinition[]? LightSnapshot { get; init; }
        public SceneShotSnapshot[]? ShotSnapshot { get; init; }
        public bool Changed { get; set; }
    }

    private sealed class MaterialEditSession
    {
        public required VectorScene Scene { get; init; }
        public required VectorSceneSnapshot Snapshot { get; init; }
        public required int[] SelectedObjects { get; init; }
        public required DrawingElementHit[] SelectedElements { get; init; }
        public required DrawingElementHit PrimaryElement { get; init; }
        public bool AutoKeyframeChanged { get; set; }
        public bool AutoKeyframePreparationAttempted { get; set; }
        public bool UndoPushed { get; set; }
        public bool HierarchyDirty { get; set; }
        public bool InspectorDirty { get; set; }
    }

    private sealed record SceneInstanceTransformPreview(
        DrawingObjectInstanceDefinition Instance,
        InstanceFrameState StartState,
        VectorScene.TransformSession Session);

    private sealed class InstanceAppearanceEditSession
    {
        public required int Frame { get; init; }
        public required DrawingObjectInstanceDefinition[] InstanceSnapshot { get; init; }
        public required string[] SelectedInstanceIds { get; init; }
        public required string PrimaryInstanceId { get; init; }
        public SceneDefinition? Scene { get; init; }
        public AnimationTimelineSnapshot? TimelineSnapshot { get; init; }
        public DrawingObjectDefinition? DrawingObject { get; init; }
        public VectorSceneSnapshot? DrawingSceneSnapshot { get; init; }
        public bool Changed { get; set; }
        public bool RebuildComposition { get; set; }
        public HashSet<string> PendingColorInstances { get; } = new(StringComparer.Ordinal);
    }

    private sealed record MarqueeMaterializationSession(
        VectorScene Scene,
        VectorSceneSnapshot Snapshot,
        int[] IndependentStrokeObjects);

    private sealed record FillPartSelectionIdentity(PointF[] InteriorProbes);

    private sealed class FillEdgeBezierArmedSession
    {
        public required VectorScene Scene { get; init; }
        public required long GeometryRevision { get; init; }
        public required DrawingStackKey StackKey { get; init; }
        public required int TargetObject { get; init; }
        public required FillBezierSegmentPiece OverlayPiece { get; init; }
        public required EditHandleKind Handle { get; init; }
        public required PointF PointerStart { get; init; }
        public required PointF LatestPointer { get; set; }
        public required Point LatestScreen { get; set; }
        public required FillEdgeBezierOverlaySegment[] PreviewSegments { get; init; }
        public required int PreviewSegmentIndex { get; init; }
        public required int Generation { get; init; }
        public required bool ResetCurvature { get; init; }
        public bool PointerMoved { get; set; }
        public bool CompleteAfterPreparation { get; set; }
        public bool PreparationPosted { get; set; }
    }

    private sealed class FillEdgeBezierEditSession
    {
        public required VectorScene Scene { get; init; }
        public required VectorSceneSnapshot Snapshot { get; init; }
        public required DrawingStackKey StackKey { get; init; }
        public required FillPartSelectionIdentity? FillPartSelection { get; init; }
        public required int ObjectIndex { get; init; }
        public required int PartIndex { get; init; }
        public required EditHandleKind Handle { get; init; }
        public required PointF PointerStart { get; init; }
        public required PointF Start { get; init; }
        public required PointF Control1 { get; init; }
        public required PointF Control2 { get; init; }
        public required PointF End { get; init; }
        public required FillBoundaryStrokeLink[] LinkedStrokes { get; init; }
        public required SharedBoundaryIntersection SharedIntersection { get; init; }
        public required bool IncludesAnchorInsertion { get; init; }
        public required PointF[][] InitialFillContours { get; init; }
        public required CubicDrawingPreviewSegment LastAppliedSegment { get; set; }
        public bool BoundaryGeometryChanged { get; set; }
        public bool Changed { get; set; }
    }

    private sealed class LineBranchDragSession
    {
        public required VectorScene Scene { get; init; }
        public required VectorSceneSnapshot Snapshot { get; init; }
        public required int ObjectIndex { get; init; }
        public required int Layer { get; init; }
        public required float SourceParameter { get; init; }
        public required PointF Anchor { get; init; }
        public required Color StrokeColor { get; init; }
        public required float Stroke { get; init; }
        public PointF End { get; set; }
        public bool DragExceeded { get; set; }
    }

    private sealed class ArcDragSession
    {
        public required VectorScene Scene { get; init; }
        public required VectorSceneSnapshot Snapshot { get; init; }
        public required int ObjectIndex { get; init; }
        public required PointF Start { get; init; }
        public required PointF End { get; init; }
        public PointF Control1 { get; init; }
        public PointF Control2 { get; init; }
        public PointF PointerStart { get; init; }
        /// <summary>
        /// Always empty for Line arcs: bending a Line must never reshape a coincident fill.
        /// </summary>
        public required FillBoundaryLineLink[] FillBoundaryLinks { get; init; }
        public bool DragExceeded { get; set; }
    }

    private sealed class CornerDragSession
    {
        public required VectorScene Scene { get; init; }
        public required VectorSceneSnapshot Snapshot { get; init; }
        /// <summary>First segment of a Line corner split, or the edited Freeform anchor owner.</summary>
        public required int FirstObjectIndex { get; init; }
        public required bool FirstSharedIsStart { get; init; }
        public required PointF FirstOppositeEndpoint { get; init; }
        /// <summary>
        /// Second segment of a Line corner split, or -1 while the session drives a Freeform anchor by
        /// node index instead.
        /// </summary>
        public required int SecondObjectIndex { get; init; }
        public required bool SecondSharedIsStart { get; init; }
        public required PointF SecondOppositeEndpoint { get; init; }
        public required PointF BaseAnchor { get; init; }
        public SplitLineCornerGeometry FirstLineGeometry { get; init; }
        public SplitLineCornerGeometry SecondLineGeometry { get; init; }
        /// <summary>Freeform node being dragged; unused by a split Line corner.</summary>
        public int NodeIndex { get; init; } = -1;
        /// <summary>Freeform node state captured when the drag started.</summary>
        public PathBezierNode BaseCorner { get; init; }
        /// <summary>
        /// Fill boundaries coincident with the dragged stroke. Line/Freeform corner drags never
        /// populate it: stroke edits are independent of any fill.
        /// </summary>
        public FillBoundaryLineLink[] FillBoundaryLinks { get; init; } = Array.Empty<FillBoundaryLineLink>();
        public bool DragExceeded { get; set; }
    }

    private sealed record ClipboardObject(
        int Layer,
        PointF Center,
        SizeF Size,
        float Angle,
        float Stroke,
        Color FillColor,
        Color StrokeColor,
        uint Atoms,
        ShapeKind Shape,
        int ShapeVertexCount,
        PointF CurveControl,
        PointF CurveControl2,
        PointF[][]? PathWorldContours,
        PathBezierNode[]? FreehandBezierWorldNodes,
        LineEndpointStyle StartEndpointStyle,
        LineEndpointStyle EndEndpointStyle,
        string? ImportedSvgSource,
        string? ImportedSvgName,
        TextObjectData? TextData,
        MixingBrushRegionData? MixingRegion,
        MixingBrushTrajectorySample[]? MixingSamples,
        BitmapObjectData? BitmapData)
    {
        public bool QuadraticLineEditing { get; init; }
        public VectorScene? Geometry { get; init; }
        public int GeometryIndex { get; init; }
        public SceneBlockChunk? BlockChunk { get; init; }
        public string? TerrainSceneId { get; init; }
    }

    private sealed record ClipboardDrawingObjectInstance(
        string DrawingObjectId,
        string SceneLayerId,
        string Name,
        InstanceFrameState BaseState,
        InstanceStateKeyframe[] StateKeyframes);

    public MainForm()
        : this(null)
    {
    }

    internal static MainForm CreateForRestart(EditorRestartState state) => new(state);

    internal static FormWindowState NormalizeRestartWindowState(FormWindowState state)
        => state == FormWindowState.Maximized
            ? FormWindowState.Maximized
            : FormWindowState.Normal;

    internal static Rectangle NormalizeRestartWindowBounds(
        Rectangle requestedBounds,
        IReadOnlyList<Rectangle> workingAreas,
        Size minimumSize)
    {
        if (workingAreas.Count == 0) return requestedBounds;

        var target = workingAreas[0];
        long largestIntersectionArea = -1;
        foreach (var workingArea in workingAreas)
        {
            var intersection = Rectangle.Intersect(requestedBounds, workingArea);
            var intersectionArea = Math.Max(0L, intersection.Width) * Math.Max(0L, intersection.Height);
            if (intersectionArea <= largestIntersectionArea) continue;
            largestIntersectionArea = intersectionArea;
            target = workingArea;
        }

        var maximumWidth = Math.Max(1, target.Width);
        var maximumHeight = Math.Max(1, target.Height);
        var minimumWidth = Math.Clamp(minimumSize.Width, 1, maximumWidth);
        var minimumHeight = Math.Clamp(minimumSize.Height, 1, maximumHeight);
        var width = Math.Clamp(requestedBounds.Width, minimumWidth, maximumWidth);
        var height = Math.Clamp(requestedBounds.Height, minimumHeight, maximumHeight);
        var maximumX = target.Right - width;
        var maximumY = target.Bottom - height;
        var x = Math.Clamp(requestedBounds.X, target.Left, maximumX);
        var y = Math.Clamp(requestedBounds.Y, target.Top, maximumY);
        return new Rectangle(x, y, width, height);
    }

    private MainForm(EditorRestartState? restartState)
    {
        QueueStageInputPreparation();
        _restoredSession = restartState is not null;
        _scene = _project.DrawingObjects[0].Scene;
        _sceneEditStage.CreateEmpty();
        _drawingObjectUnderlayStage.CreateEmpty();
        Text = "Vector 2D Animation Engine";
        Icon = _applicationIcon;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.Dpi;
        Width = 1480;
        Height = 920;
        MinimumSize = new Size(ResponsiveMinimumLogicalWidth, ResponsiveMinimumLogicalHeight);
        Padding = new Padding(1);
        BackColor = Theme.Border;
        Font = Theme.UiFont();
        KeyPreview = true;

        _stage = new StageControl(_scene)
        {
            ContinuousSceneRefreshEnabled = true,
            ExperimentalSceneLightingEnabled = _applicationSettings.ExperimentalSceneLightingEnabled,
            NavigationPreviewEnabled = _applicationSettings.NavigationPreviewEnabled,
            Experimental3DEnabled = _applicationSettings.Experimental3DEnabled,
            SimpleSelectionHighlightEnabled = _applicationSettings.SimpleSelectionHighlightEnabled,
            SymbolEditingVeilOpacityPercent = _applicationSettings.SymbolEditingVeilOpacityPercent,
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(_applicationSettings.WorkspaceColorArgb)
        };
        _stage.AllowDrop = true;
        BindStageBitmapImageResolvers(_stage);
        BuildStageContextMenu();
        BuildScene3DContextMenu();
        _timeline = new TimelineStrip(_scene) { Height = TimelinePanelDefaultHeight };
        _timeline.SimpleSelectionHighlightEnabled = _applicationSettings.SimpleSelectionHighlightEnabled;
        _timeline.SetSelectionBorderDashed(_applicationSettings.MarqueeBorderDashed);
        _stage.SetMarqueeBorderDashed(_applicationSettings.MarqueeBorderDashed);
        _timelinePanelMinimumSize = _timeline.MinimumSize;
        _timeline.PlaybackFps = _playbackSettings.Fps;
        _topPlaybackFps.Value = _playbackSettings.Fps;
        _timeline.FrameWidth = _applicationSettings.TimelineFrameWidth;
        _timeline.SetExperimental3DEnabled(_applicationSettings.Experimental3DEnabled);
        _shotDirectorPanel.SetExperimental3DEnabled(_applicationSettings.Experimental3DEnabled);
        _sceneEditorPanel.SetExperimental3DEnabled(_applicationSettings.Experimental3DEnabled);
        _libraryVaultPanel.SetExperimental3DEnabled(_applicationSettings.Experimental3DEnabled);
        _timeline.FrameHeightPreset = _applicationSettings.TimelineFrameHeight;
        _timeline.SetExposureAppearance(_applicationSettings.TimelineExposureColorMode,
            Color.FromArgb(_applicationSettings.TimelineExposureColorArgb), _applicationSettings.TimelineExposureOutlineVisible);
        _timeline.AutoKeyframeEnabled = _applicationSettings.TimelineAutoKeyframeEnabled;
        _drawSettingsPanel = new DrawSettingsPanel(_drawSettings);
        _drawSettingsPanel.SetPencilPresentation();
        _shapeSettingsPanel = new ShapeSettingsPanel();
        _brushTipPanel.SetBrushShape(_brushShape);
        _brushTipPanel.SetBrushStrokeSettings(
            _drawSettings.BrushFrequency,
            _drawSettings.BrushContinuous,
            _brushStrokeWidthPoints,
            _drawSettings.PressureBrushSmoothing);
        _mixingBrushSettingsPanel.SetSettings(_drawSettings.MixingBrushSettings);
        _drawSnappingStrip = new DrawSnappingStrip(_drawSettings, this);
        _drawSettings.Changed += (_, _) => ResetSmartSnapping();
        _shapeFlyoutHideTimer.Interval = 100;
        _shapeFlyoutHideTimer.Tick += (_, _) => UpdateShapeToolFlyoutVisibility();
        _lineFlyoutHideTimer.Interval = 100;
        _lineFlyoutHideTimer.Tick += (_, _) => UpdateLineToolFlyoutVisibility();
        _brushFlyoutHideTimer.Interval = 100;
        _brushFlyoutHideTimer.Tick += (_, _) => UpdateBrushToolFlyoutVisibility();
        _selectionToolGroup.HideTimer.Tick += (_, _) => UpdateToolPairFlyoutVisibility(_selectionToolGroup);
        _lassoToolGroup.HideTimer.Tick += (_, _) => UpdateToolPairFlyoutVisibility(_lassoToolGroup);
        _transformToolGroup.HideTimer.Tick += (_, _) => UpdateToolPairFlyoutVisibility(_transformToolGroup);
        _paintToolGroup.HideTimer.Tick += (_, _) => UpdateToolPairFlyoutVisibility(_paintToolGroup);
        _vaultDrawerTimer.Tick += (_, _) => TickVaultDrawer();
        _workspacePanelAnimationTimer.Tick += (_, _) => TickWorkspacePanelAnimation();
        _lineDragPreviewTimer.Tick += (_, _) => TickLineDragPreview();
        _instanceAppearancePreviewTimer.Tick += (_, _) => FlushInstanceAppearancePreview();
        BuildUi();
        HookEvents();
        Shown += PreparePanCursors;
        UiLocalization.Watch(this);
        UiLocalization.Watch(_mainMenu);
        UiLocalization.Watch(_menuBar);
        UiLocalization.Watch(_stageContextMenu);
        UiLocalization.Watch(_scene3DContextMenu);
        if (restartState is null) CreateNewProject();
        else RestoreProjectTabs(restartState);
        UpdateShotDirectorWorkspace();
        RefreshShotDirector(force: true);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        RefreshShortcutMenuDisplay();
        if (restartState is not null)
        {
            StartPosition = FormStartPosition.Manual;
            var workingAreas = Screen.AllScreens
                .OrderByDescending(screen => screen.Primary)
                .Select(screen => screen.WorkingArea)
                .ToArray();
            Bounds = NormalizeRestartWindowBounds(restartState.WindowBounds, workingAreas, MinimumSize);
            AppLog.Info($"Restored main-window bounds to {Bounds} from {restartState.WindowBounds}.");
            Shown += RestorePresentation;

            void RestorePresentation(object? sender, EventArgs e)
            {
                Shown -= RestorePresentation;
                RestoreRestartPresentation(restartState);
            }
        }
    }

    public event EventHandler<EditorRestartRequestedEventArgs>? RestartRequested;
    public event EventHandler? ProcessRestartRequested;

    // The canvas menu keeps one flat action per task (Delete, Break Apart) and folds
    // related commands into four groups so similar operations are no longer scattered
    // across the whole list. Each group only appears when it has a usable command.
    private void BuildStageContextMenu()
    {
        _lineGroupMenuItem.DropDown = new AnimatedContextMenuStrip();
        _lineGroupMenuItem.DropDownItems.AddRange(new ToolStripItem[]
        {
            _convertLineToFillMenuItem,
            _mergeAndSimplifyLinesMenuItem
        });
        _transformGroupMenuItem.DropDown = new AnimatedContextMenuStrip();
        _transformGroupMenuItem.DropDownItems.AddRange(new ToolStripItem[]
        {
            _flipHorizontalMenuItem,
            _flipVerticalMenuItem,
            _fitBitmapToCanvasMenuItem,
            new ToolStripSeparator(),
            _bringForwardMenuItem,
            _sendBackwardMenuItem
        });
        _symbolGroupMenuItem.DropDown = new AnimatedContextMenuStrip();
        _symbolGroupMenuItem.DropDownItems.AddRange(new ToolStripItem[]
        {
            _exportSymbolSvgMenuItem,
            _exportSymbolFileMenuItem,
            new ToolStripSeparator(),
            _importSymbolFileMenuItem
        });
        _stageContextMenu.Items.AddRange(new ToolStripItem[]
        {
            _deleteNestedInstanceMenuItem,
            _convertToSymbolMenuItem,
            _groupSelectionMenuItem,
            _breakApartMenuItem,
            _lineGroupMenuItem,
            _transformGroupMenuItem,
            _symbolGroupMenuItem
        });
        _deleteNestedInstanceMenuItem.Click += (_, _) =>
        {
            if (!_playing && _selectedSceneInstanceIds.Contains(_stageContextMenuNestedInstanceId))
                DeleteSelectedObject();
        };
        _breakApartMenuItem.Tag = ShortcutCommandIds.BreakApart;
        _flipHorizontalMenuItem.Tag = ShortcutCommandIds.FlipHorizontal;
        _flipVerticalMenuItem.Tag = ShortcutCommandIds.FlipVertical;
        _convertLineToFillMenuItem.Tag = ShortcutCommandIds.ConvertLineToFill;
        _mergeAndSimplifyLinesMenuItem.Tag = ShortcutCommandIds.MergeLines;
        _breakApartMenuItem.Click += (_, _) => BreakApartStageSelection();
        _convertToSymbolMenuItem.Click += (_, _) => ConvertStageSelectionToSymbol();
        _groupSelectionMenuItem.Click += (_, _) => GroupStageSelection();
        _flipHorizontalMenuItem.Click += (_, _) => FlipSelectedDrawingObjects(horizontal: true);
        _flipVerticalMenuItem.Click += (_, _) => FlipSelectedDrawingObjects(horizontal: false);
        _fitBitmapToCanvasMenuItem.Click += (_, _) => FitSelectedBitmapsToCanvas();
        _bringForwardMenuItem.Click += (_, _) => MoveSelectedDrawingObjectsInStack(1);
        _sendBackwardMenuItem.Click += (_, _) => MoveSelectedDrawingObjectsInStack(-1);
        _convertLineToFillMenuItem.Click += (_, _) => ConvertStageContextLineToFill();
        _mergeAndSimplifyLinesMenuItem.Click += (_, _) => MergeAndSimplifyLineSegments(_stageContextMenuLocation);
        _exportSymbolSvgMenuItem.Click += (_, _) =>
        {
            if (ActiveDrawingObject() is { } drawingObject) ExportDrawingObjectSvg(drawingObject.Id);
        };
        _exportSymbolFileMenuItem.Click += (_, _) =>
        {
            if (ActiveDrawingObject() is { } drawingObject) ExportDrawingObjectSymbolPackage(drawingObject.Id);
        };
        _importSymbolFileMenuItem.Click += (_, _) => ImportDrawingObjectSymbolPackage();
        _stageContextMenu.Opening += (_, _) =>
        {
            RefreshShortcutMenuDisplay();
            _stageContextMenuLineObject = -1;
            _stageContextMenuNestedInstanceId = "";
            _stageContextMenuBreakApartObjects = [];
            _stageContextMenuBreakApartInstances = [];
            var hasContextSceneInstance = SelectSceneContextInstance(_stageContextMenuLocation);
            if (hasContextSceneInstance) _stageContextMenuNestedInstanceId = _selectedSceneInstanceId;
            if (TryGetStageContextNestedInstance(_stageContextMenuLocation, out var nestedInstance))
            {
                _stageContextMenuNestedInstanceId = nestedInstance.Id;
                if (!_selectedSceneInstanceIds.Contains(nestedInstance.Id))
                {
                    SetSceneInstanceSelection(nestedInstance);
                    UpdateInspector();
                }
            }

            var canDeleteNestedInstance = !hasContextSceneInstance && !string.IsNullOrWhiteSpace(_stageContextMenuNestedInstanceId);
            if (!canDeleteNestedInstance
                && !hasContextSceneInstance
                && TryGetStageContextDrawingElement(_stageContextMenuLocation, out var contextElement)
                && !_selectedElements.Any(hit => hit.Key == contextElement.Key)
                && !_selectedObjects.Contains(contextElement.Key.ObjectIndex))
            {
                SetSelection(contextElement);
                UpdateInspector();
            }

            var drawingTargets = SelectedActiveDrawingObjectIndices();
            var bitmapTargets = drawingTargets
                .Where(index => _scene.ShapeKind[index] == ShapeKind.Bitmap
                    && _scene.TryGetBitmapObjectData(index, out _))
                .ToArray();
            var selectedInstances = SelectedSceneInstances();
            var breakApartWorkspace = IsDrawingWorkspaceContext || IsSceneDrawingAvailable();
            var hasBreakApartTarget = selectedInstances.Count > 0 || drawingTargets.Length > 0;
            var canBreakInstances = breakApartWorkspace
                && !DrawingToolsBlocked()
                && selectedInstances.Count > 0
                && selectedInstances.All(CanBreakApartInstance);
            var canBreakObject = breakApartWorkspace
                && !DrawingToolsBlocked()
                && selectedInstances.Count == 0
                && _selectedElements.Count == 0
                && drawingTargets.Length > 0
                && drawingTargets.All(CanBreakApartObject);
            if (canBreakInstances)
            {
                _stageContextMenuBreakApartInstances = selectedInstances.Select(instance => instance.Id).ToArray();
            }
            else if (canBreakObject)
            {
                _stageContextMenuBreakApartObjects = drawingTargets;
            }
            var commandTargetCount = canDeleteNestedInstance ? selectedInstances.Count : drawingTargets.Length;
            var canBringForward = selectedInstances.Count > 0
                ? CanMoveSelectedInstancesInStack(1)
                : _scene.CanMoveObjectsInLayerStack(drawingTargets, 1, _frame);
            var canSendBackward = selectedInstances.Count > 0
                ? CanMoveSelectedInstancesInStack(-1)
                : _scene.CanMoveObjectsInLayerStack(drawingTargets, -1, _frame);
            _deleteNestedInstanceMenuItem.Visible = canDeleteNestedInstance || hasContextSceneInstance;
            _deleteNestedInstanceMenuItem.Enabled = !_playing;
            _convertToSymbolMenuItem.Enabled = CanConvertStageSelectionToSymbol();
            _groupSelectionMenuItem.Enabled = CanGroupStageSelection();
            _breakApartMenuItem.Visible = breakApartWorkspace && hasBreakApartTarget;
            _breakApartMenuItem.Enabled = canBreakInstances || canBreakObject;
            var containsNonFlippableObject = !canDeleteNestedInstance
                && drawingTargets.Any(index => IsWholeObjectOnlyObject(index)
                    && _scene.ShapeKind[index] != ShapeKind.Bitmap);
            _flipHorizontalMenuItem.Enabled = commandTargetCount > 0 && !containsNonFlippableObject;
            _flipVerticalMenuItem.Enabled = commandTargetCount > 0 && !containsNonFlippableObject;
            var canFitBitmap = bitmapTargets.Any(CanFitBitmapToCanvas);
            _fitBitmapToCanvasMenuItem.Visible = canFitBitmap;
            _fitBitmapToCanvasMenuItem.Enabled = canFitBitmap;
            _bringForwardMenuItem.Enabled = canBringForward;
            _sendBackwardMenuItem.Enabled = canSendBackward;
            _mergeAndSimplifyLinesMenuItem.Enabled = IsEditableDrawingContext() && !DrawingToolsBlocked()
                && CollectLineMergeTargets(_stageContextMenuLocation, out _).Count >= 2;
            // Exporting a whole symbol is a document action, so it stays available
            // regardless of which drawing tools are active.
            var exportSymbol = ActiveDrawingObject();
            _exportSymbolSvgMenuItem.Enabled = exportSymbol is not null;
            _exportSymbolFileMenuItem.Enabled = exportSymbol is not null;
            if (TryGetStageContextLineObject(_stageContextMenuLocation, out var objectIndex))
            {
                _stageContextMenuLineObject = objectIndex;
            }

            var selectedLines = _selectedObjects
                .Where(index => _scene.CanConvertLineToFill(index, _frame))
                .Distinct()
                .ToArray();
            var targetCount = _stageContextMenuLineObject >= 0 && !selectedLines.Contains(_stageContextMenuLineObject)
                ? 1
                : selectedLines.Length;
            _convertLineToFillMenuItem.Enabled = targetCount > 0;
            _convertLineToFillMenuItem.Text = UiLocalization.T(
                targetCount > 1 ? "Convert Lines to Fill" : "Convert Line to Fill");

            _lineGroupMenuItem.Visible = _convertLineToFillMenuItem.Enabled || _mergeAndSimplifyLinesMenuItem.Enabled;
            _transformGroupMenuItem.Visible = !canDeleteNestedInstance;
            _symbolGroupMenuItem.Visible = true;
        };
        BuildRandomFractureContextMenu();
        BuildSmartLayoutMenu();
        BuildStageObjectCommandMenu();
    }

    private static Label CreateApplicationMark(Icon icon)
    {
        var mark = new Label
        {
            AccessibleName = "Vector 2D Animation Engine",
            Width = 36, Height = 30, BackColor = Theme.App
        };
        using var source = new Icon(icon, 64, 64);
        var image = source.ToBitmap();
        // Map the two icon colors to light ink and cyan, retaining edge coverage.
        var lightInk = new Bitmap(image.Width, image.Height);
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
        {
            var pixel = image.GetPixel(x, y);
            if (pixel.A == 0) continue;
            var facet = (pixel.G - 0x35) / (float)(0x96 - 0x35);
            var color = Theme.Mix(Color.FromArgb(232, 241, 243), Color.FromArgb(78, 201, 211), facet);
            lightInk.SetPixel(x, y, Color.FromArgb(pixel.A, color));
        }
        mark.Disposed += (_, _) =>
        {
            image.Dispose();
            lightInk.Dispose();
        };
        mark.Paint += (_, e) =>
        {
            var size = Math.Min(mark.Width, mark.Height) / 2;
            if (size < 1) return;
            var bounds = new Rectangle((mark.Width - size) / 2, (mark.Height - size) / 2, size, size);
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            e.Graphics.DrawImage(mark.BackColor.GetBrightness() < 0.55f ? lightInk : image, bounds);
        };
        return mark;
    }

    private void BuildUi()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = TitleRowHeight, BackColor = Theme.App };
        _topBar = top;
        Controls.Add(top);
        RegisterWindowDrag(top);
        _menuBar.Dock = DockStyle.None;
        _menuBar.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
        _menuBar.CanOverflow = true;
        _menuBar.Left = 8;
        _menuBar.Top = 2;
        _menuBar.Width = 720;
        _menuBar.Height = 32;
        _menuBar.AutoSize = false;
        _menuBar.BackColor = Theme.App;
        _menuBar.ForeColor = Theme.SecondaryText;
        _menuBar.Font = Theme.UiFont(9f);
        _menuBar.RenderMode = ToolStripRenderMode.Professional;
        _menuBar.Renderer = new MenuBarRenderer();
        _menuBar.AccessibleName = "Main menu";
        top.Controls.Add(_menuBar);
        MainMenuStrip = _menuBar;
        BuildMainMenu();
        var mark = CreateApplicationMark(_applicationIcon);
        _applicationMark = mark;
        RegisterWindowDrag(mark);
        top.Controls.Add(mark);
        top.Controls.Add(_projectTabStrip);
        RegisterWindowDrag(_projectTabStrip);
        _projectTabStrip.RenameRequested += BeginProjectTitleEdit;
        _projectTitleEditor = new TextBox
        {
            AccessibleName = UiLocalization.T("Click to rename project"),
            Visible = false,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Top,
            ForeColor = Theme.Text,
            Font = Theme.UiFont(9.5f, FontStyle.Bold)
        };
        _projectTitleEditor.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                CommitProjectTitleEdit();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CancelProjectTitleEdit();
            }
        };
        _projectTitleEditor.Leave += (_, _) => CommitProjectTitleEdit();
        top.Controls.Add(_projectTitleEditor);
        top.Paint += (_, e) =>
        {
            if (_projectTitleEditor.Visible)
            {
                using var pen = new Pen(Theme.Accent);
                e.Graphics.DrawLine(pen, _projectTitleEditor.Left, _projectTitleEditor.Bottom, _projectTitleEditor.Right, _projectTitleEditor.Bottom);
            }
        };
        _propertiesPanelButton = new SvgIconButton(SvgIconKind.PropertiesPanel)
        {
            IsHeaderAction = true,
            AccessibleName = "Properties panel",
            AccessibleRole = AccessibleRole.CheckButton
        };
        UpdateToolbarTogglePresentation(_propertiesPanelButton, active: true, name: "Properties panel");
        _propertiesPanelButton.Click += (_, _) => ToggleInspectorPanel();
        _propertiesPanelButton.MouseEnter += (_, _) => _toolTip.ShowFor(_propertiesPanelButton, "Properties (F1)");
        _propertiesPanelButton.MouseLeave += (_, _) => _toolTip.HideTip();
        _timelinePanelButton = new SvgIconButton(SvgIconKind.TimelinePanel)
        {
            IsHeaderAction = true,
            AccessibleName = "Timeline panel",
            AccessibleRole = AccessibleRole.CheckButton
        };
        UpdateToolbarTogglePresentation(_timelinePanelButton, active: true, name: "Timeline panel");
        _timelinePanelButton.Click += (_, _) => ToggleTimelinePanel();
        _timelinePanelButton.MouseEnter += (_, _) => _toolTip.ShowFor(_timelinePanelButton, "Timeline (F2)");
        _timelinePanelButton.MouseLeave += (_, _) => _toolTip.HideTip();
        var playbackFpsLabel = new Label
        {
            Text = "FPS",
            AutoSize = true,
            MinimumSize = new Size(40, Theme.ControlHeightCompact),
            Width = 40,
            Height = Theme.ControlHeightCompact,
            ForeColor = Theme.SecondaryText,
            BackColor = Color.Transparent,
            Font = Theme.UiFont(),
            TextAlign = ContentAlignment.MiddleRight,
            AccessibleName = "Animation frame rate"
        };
        _topPlaybackFpsLabel = playbackFpsLabel;
        Theme.StyleNumeric(_topPlaybackFps);
        top.Controls.Add(playbackFpsLabel);
        top.Controls.Add(_topPlaybackFps);
        Theme.StyleToolbarButton(_renderPreviewButton);
        _renderPreviewButton.Click += (_, _) => ShowRenderPreview();
        _renderPreviewButton.MouseEnter += (_, _) => _toolTip.ShowFor(_renderPreviewButton, "Quick preview (Ctrl+Enter)");
        _renderPreviewButton.MouseLeave += (_, _) => _toolTip.HideTip();
        top.Controls.Add(_renderPreviewButton);
        var settings = CreateWindowButton(WindowChromeButtonKind.Settings, "Settings");
        _settingsWindowButton = settings;
        settings.Click += (_, _) => ShowSettings();
        settings.MouseEnter += (_, _) => _toolTip.ShowFor(settings, "Settings");
        settings.MouseLeave += (_, _) => _toolTip.HideTip();
        var minimize = CreateWindowButton(WindowChromeButtonKind.Minimize, "Minimize");
        _minimizeWindowButton = minimize;
        minimize.Click += (_, _) => WindowState = FormWindowState.Minimized;
        minimize.MouseEnter += (_, _) => _toolTip.ShowFor(minimize, "Minimize");
        minimize.MouseLeave += (_, _) => _toolTip.HideTip();
        _maximizeButton = CreateWindowButton(WindowChromeButtonKind.Maximize, "Maximize");
        _maximizeButton.Click += (_, _) => ToggleMaximized();
        _maximizeButton.MouseEnter += (_, _) => _toolTip.ShowFor(_maximizeButton,
            WindowState == FormWindowState.Maximized ? "Restore" : "Maximize");
        _maximizeButton.MouseLeave += (_, _) => _toolTip.HideTip();
        var close = CreateWindowButton(WindowChromeButtonKind.Close, "Close");
        _closeWindowButton = close;
        close.Click += (_, _) => Close();
        close.MouseEnter += (_, _) => _toolTip.ShowFor(close, "Close");
        close.MouseLeave += (_, _) => _toolTip.HideTip();
        top.Controls.Add(settings);
        top.Controls.Add(minimize);
        top.Controls.Add(_maximizeButton);
        top.Controls.Add(close);
        top.Resize += (_, _) => LayoutTopBar();
        _menuBar.Layout += (_, _) => LayoutTopBar();
        LayoutTopBar();
        UpdateWindowChromeState();

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.App };
        Controls.Add(body);
        body.BringToFront();
        _workspaceHeader.Dock = DockStyle.Top;
        _workspaceHeader.Height = WorkspaceTabs.TopNavigationHeight;
        _workspaceHeader.BackColor = Theme.Top;
        body.Controls.Add(_workspaceHeader);
        _workspaceTabs.Dock = DockStyle.Top;
        _workspaceHeader.Controls.Add(_workspaceTabs);
        _drawingObjectRow.Dock = DockStyle.Bottom;
        _drawingObjectRow.Height = 36;
        _drawingObjectRow.BackColor = Theme.Top;
        _workspaceHeader.Controls.Add(_drawingObjectRow);
        _drawingObjectTabs.Dock = DockStyle.Fill;
        _drawingObjectTabs.BackColor = Theme.Top;
        _drawingObjectTabs.FlowDirection = FlowDirection.LeftToRight;
        _drawingObjectTabs.WrapContents = false;
        _drawingObjectTabs.Padding = new Padding(8, 2, 4, 1);
        _drawingObjectTabs.Margin = Padding.Empty;
        _drawingObjectTabs.AccessibleRole = AccessibleRole.PageTabList;
        _drawSnappingStrip.Margin = Padding.Empty;
        _drawingObjectRow.Controls.Add(_drawingObjectTabs);
        BuildDrawingObjectTabs();

        var vaultDrawer = new Panel
        {
            Left = 0,
            Top = _workspaceHeader.Height,
            Width = _vaultDrawerExpandedWidth,
            BackColor = Theme.ControlOutline,
            Padding = new Padding(0, 0, 1, 0),
            Visible = false
        };
        _vaultDrawer = vaultDrawer;
        var vaultScroll = new ThemedScrollPanel
        {
            Dock = DockStyle.Fill,
            AccessibleName = UiLocalization.T("Vault"),
            AccessibleDescription = UiLocalization.T("Project Assets")
        };
        // A short Stage can otherwise leave only the categories visible above the tool row.
        void FitVaultContent()
        {
            var minimumHeight = ScaleResponsive(164, vaultScroll.DeviceDpi / 96d);
            _libraryVaultPanel.MinimumSize = new Size(0, minimumHeight);
            vaultScroll.ShowScrollBar = vaultScroll.ClientSize.Height < minimumHeight;
        }
        _libraryVaultPanel.Dock = DockStyle.Fill;
        _libraryVaultPanel.Margin = Padding.Empty;
        vaultScroll.Content.Controls.Add(_libraryVaultPanel);
        vaultScroll.ClientSizeChanged += (_, _) => FitVaultContent();
        vaultScroll.DpiChangedAfterParent += (_, _) => FitVaultContent();
        vaultDrawer.Controls.Add(vaultScroll);
        FitVaultContent();
        body.Controls.Add(vaultDrawer);

        _inspectorHost.Dock = DockStyle.Right;
        _inspectorHost.Width = _inspectorPanelExpandedWidth;
        _inspectorHost.BackColor = Theme.App;
        _inspectorHost.Padding = new Padding(12, 12, 12, 10);
        // The active inspector page owns scrolling. A second auto-scroll host resets the child page during refresh.
        _inspectorHost.AutoScroll = false;
        // Body and category rail are separate cards, so each keeps its own rounded frame.
        _inspectorHost.Paint += (_, e) => PaintInspectorHostCards(e.Graphics);
        body.Controls.Add(_inspectorHost);
        BuildInspectorPages(_inspectorHost);

        var stagePanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Stage };
        body.Controls.Add(stagePanel);
        stagePanel.BringToFront();
        var metrics = _stageMetrics;
        metrics.Dock = DockStyle.Top;
        UpdateStageActionRowHeight();
        metrics.BackColor = Theme.Top;
        BuildEraserOptionsStrip(metrics);
        Theme.StyleButton(_sceneDimensionButton);
        _sceneDimensionButton.Top = 3;
        Theme.StyleButton(_sceneProjectionButton);
        _sceneProjectionButton.Top = 3;
        var zoomIn = new SvgIconButton(SvgIconKind.ZoomIn)
        {
            Width = 28,
            Height = 28,
            Top = 3,
            IsHeaderAction = true,
            AccessibleName = "Zoom in"
        };
        Theme.StyleToolbarButton(zoomIn);
        zoomIn.Click += (_, _) =>
        {
            ZoomActiveView(1.22f);
            UpdateStatusBar();
        };
        var zoomOut = new SvgIconButton(SvgIconKind.ZoomOut)
        {
            Width = 28,
            Height = 28,
            Top = 3,
            IsHeaderAction = true,
            AccessibleName = "Zoom out"
        };
        Theme.StyleToolbarButton(zoomOut);
        zoomOut.Click += (_, _) =>
        {
            ZoomActiveView(0.82f);
            UpdateStatusBar();
        };
        metrics.Controls.Add(_sceneDimensionButton);
        metrics.Controls.Add(_sceneProjectionButton);
        metrics.Controls.Add(zoomIn);
        metrics.Controls.Add(zoomOut);
        var vaultButton = new SvgIconButton(SvgIconKind.Vault)
        {
            IsHeaderAction = true,
            AccessibleName = "Vault",
            AccessibleRole = AccessibleRole.CheckButton
        };
        _vaultButton = vaultButton;
        UpdateToolbarTogglePresentation(vaultButton, active: false, name: "Vault");
        vaultButton.MouseEnter += (_, _) => _toolTip.ShowFor(vaultButton, "Vault");
        vaultButton.MouseLeave += (_, _) => _toolTip.HideTip();
        vaultButton.Click += (_, _) => ToggleVaultDrawer();
        metrics.Controls.Add(vaultButton);
        metrics.Controls.Add(_propertiesPanelButton);
        metrics.Controls.Add(_timelinePanelButton);
        metrics.Controls.Add(_drawSnappingStrip);
        var viewActions = new[] { vaultButton, _propertiesPanelButton, _timelinePanelButton, zoomOut, zoomIn };
        var layingOutMetricActions = false;
        void LayoutMetricActions()
        {
            if (layingOutMetricActions) return;
            layingOutMetricActions = true;
            try { PositionMetricActions(); }
            finally { layingOutMetricActions = false; }
        }

        void PositionMetricActions()
        {
            var scale = metrics.DeviceDpi / 96d;
            var rightInset = ScaleResponsive(8, scale);
            var actionGap = ScaleResponsive(12, scale);
            var pairGap = ScaleResponsive(4, scale);
            var groupGap = ScaleResponsive(12, scale);
            var side = ScaleResponsive(26, scale);
            var contentHeight = metrics.DisplayRectangle.Height;
            foreach (var button in viewActions)
                button.SetBounds(button.Left, (contentHeight - side) / 2, side, side);
            var right = metrics.ClientSize.Width - rightInset;
            if (_workspaceNavigationMerged) right -= _workspaceTabs.GridControlsWidth + actionGap;
            if (_sceneDimensionButton.Visible)
            {
                _sceneDimensionButton.Size = new Size(ScaleResponsive(38, scale), side);
                _sceneDimensionButton.Top = (contentHeight - _sceneDimensionButton.Height) / 2;
                _sceneDimensionButton.Left = right - _sceneDimensionButton.Width;
                right = _sceneDimensionButton.Left - pairGap;
            }

            if (_sceneProjectionButton.Visible)
            {
                _sceneProjectionButton.Size = new Size(ScaleResponsive(100, scale), side);
                _sceneProjectionButton.Top = (contentHeight - _sceneProjectionButton.Height) / 2;
                _sceneProjectionButton.Left = right - _sceneProjectionButton.Width;
                right = _sceneProjectionButton.Left - pairGap;
            }

            if (_sceneDimensionButton.Visible || _sceneProjectionButton.Visible)
            {
                right -= groupGap - pairGap;
            }

            zoomIn.Left = right - zoomIn.Width;
            zoomOut.Left = zoomIn.Left - pairGap - zoomOut.Width;
            _timelinePanelButton.Left = zoomOut.Left - groupGap - _timelinePanelButton.Width;
            _propertiesPanelButton.Left = _timelinePanelButton.Left - pairGap - _propertiesPanelButton.Width;
            vaultButton.Left = _propertiesPanelButton.Left - pairGap - vaultButton.Width;
            var contentRight = vaultButton.Left - actionGap;
            if (_eraserOptionsStrip.Visible)
            {
                var preferred = _eraserOptionsStrip.GetPreferredSize(Size.Empty);
                _eraserOptionsStrip.SetBounds(Math.Max(0, contentRight - preferred.Width),
                    Math.Max(0, (contentHeight - preferred.Height) / 2), preferred.Width, preferred.Height);
                contentRight = _eraserOptionsStrip.Left - actionGap;
            }
            var inlineSymbol = ReferenceEquals(_drawingObjectTabs.Parent, metrics);
            var rowHeight = Math.Max(0, contentHeight - 1);
            var symbolLeft = _workspaceNavigationMerged && !_workspaceTabs.NavigationInTitle
                ? _workspaceTabs.PreferredNavigationWidth + actionGap : 0;
            if (_drawSnappingStrip.Visible)
            {
                var symbolWidth = inlineSymbol ? InlineSymbolWidth() : 0;
                var symbolGap = inlineSymbol ? actionGap : 0;
                var snappingHeight = ScaleResponsive(DrawSnappingStrip.LogicalHeight, scale);
                var snappingTop = Math.Max(0, (metrics.ClientSize.Height - snappingHeight) / 2);
                _drawSnappingStrip.Height = snappingHeight;
                var snappingWidth = _drawSnappingStrip.LayoutHeaderControls(
                    contentRight - symbolLeft - symbolWidth - symbolGap);
                var rightAlignedLeft = Math.Max(0, contentRight - snappingWidth);
                var snappingLeft = rightAlignedLeft;
                if (inlineSymbol)
                {
                    var centeredLeft = (metrics.ClientSize.Width - snappingWidth) / 2;
                    snappingLeft = Math.Clamp(centeredLeft,
                        Math.Min(symbolLeft + symbolWidth + symbolGap, rightAlignedLeft), rightAlignedLeft);
                }
                _drawSnappingStrip.SetBounds(snappingLeft, snappingTop, snappingWidth, snappingHeight);
                contentRight = snappingLeft - symbolGap;
            }
            if (inlineSymbol)
            {
                _drawingObjectTabs.SetBounds(symbolLeft, 0, Math.Max(0, contentRight - symbolLeft), rowHeight);
                LayoutNewSymbolButton();
            }
        }
        metrics.Resize += (_, _) => LayoutMetricActions();
        metrics.Layout += (_, _) => LayoutMetricActions();
        _drawSnappingStrip.VisibleChanged += (_, _) => LayoutMetricActions();
        _sceneDimensionButton.VisibleChanged += (_, _) => LayoutMetricActions();
        _sceneProjectionButton.VisibleChanged += (_, _) => LayoutMetricActions();
        _eraserOptionsStrip.VisibleChanged += (_, _) => LayoutMetricActions();
        LayoutMetricActions();
        _eraserOptionsStrip.BringToFront();
        _projectTabStrip.NewProjectRequested += CreateNewProjectFromCommand;
        _projectTabStrip.TabSelected += SelectProjectTab;
        _projectTabStrip.TabClosed += CloseProjectTab;
        UiComposition.MountVertical(stagePanel, [new(metrics)], _stage);

        var tools = _toolPalette;
        tools.BackColor = Theme.Top;
        tools.FlowDirection = FlowDirection.LeftToRight;
        tools.WrapContents = false;
        tools.Margin = Padding.Empty;
        tools.AccessibleName = "Tools";
        tools.AccessibleRole = AccessibleRole.ToolBar;
        tools.Paint += PaintToolPalette;
        // Flyouts share the drawer's host so the leftmost groups can open above Vault.
        AddToolPairGroup(tools, body, _selectionToolGroup);
        AddToolPairGroup(tools, body, _lassoToolGroup);
        AddToolPairGroup(tools, body, _transformToolGroup);
        AddShapeToolGroup(tools, body);
        AddLineToolGroup(tools, body);
        AddBrushToolGroup(tools, body);
        AddTool(tools, SvgIconKind.Text, ToolMode.Text, "Text Tool");
        AddToolPairGroup(tools, body, _paintToolGroup);
        AddTool(tools, SvgIconKind.Eyedropper, ToolMode.Eyedropper, "Eyedropper Tool");
        AddTool(tools, SvgIconKind.Snap, ToolMode.SnapPoint, "Snap Point Tool");
        AddTool(tools, SvgIconKind.Eraser, ToolMode.Eraser, "Eraser Tool");
        AddTool(tools, SvgIconKind.BlockPaint, ToolMode.BlockPaint, "Block Paint Tool");
        AddTool(tools, SvgIconKind.BlockErase, ToolMode.BlockErase, "Block Erase Tool");
        AddNativeExtensionToolbarOptions(tools);
        AddObjectDrawingToggle(tools);

        stagePanel.Controls.Add(tools);
        tools.VisibleChanged += (_, _) => LayoutToolPalette();
        tools.BringToFront();
        AttachSceneSpatialControls(stagePanel, metrics);
        AttachShotPreviewOverlay(stagePanel, metrics);
        var lastStageHeight = stagePanel.ClientSize.Height;
        stagePanel.ClientSizeChanged += (_, _) =>
        {
            var previousHeight = lastStageHeight;
            lastStageHeight = stagePanel.ClientSize.Height;
            if (TimelineHeightResizeActive) UpdateNavigationStatusThrottled();
            else RefreshWorkspaceNavigationLayout();
            LayoutToolPalette();
            // The fixed palette never moves, so newly exposed child windows need
            // their own paint before the next timeline preview arrives.
            if (TimelineHeightResizeActive && ToolPaletteOnLeft && tools.Visible && lastStageHeight > previousHeight)
            {
                var exposed = Rectangle.Intersect(tools.ClientRectangle,
                    new Rectangle(0, previousHeight - tools.Top, tools.Width, lastStageHeight - previousHeight));
                if (exposed.Height > 0)
                {
                    tools.Invalidate(exposed, invalidateChildren: true);
                    tools.Update();
                    foreach (Control button in tools.Controls)
                        if (button.Visible && button.Bounds.IntersectsWith(exposed)) button.Update();
                }
            }
            // The drawer bottoms out at the stage edge, which the timeline band moves.
            if (!TimelineHeightResizeActive || vaultDrawer.Visible) LayoutVaultDrawer();
        };
        stagePanel.LocationChanged += (_, _) => LayoutVaultDrawer();
        _stage.LocationChanged += (_, _) =>
        {
            LayoutToolPalette();
            LayoutVaultDrawer();
        };
        LayoutToolPalette();
        vaultDrawer.BringToFront();
        body.Resize += (_, _) => LayoutVaultDrawer();
        LayoutVaultDrawer();
        RefreshToolButtons();

        InitializeShotDirector();
        _timeline.DockToWorkbench(_inspectorHost);
        _timeline.CanStartHeightResize = () => _timelinePanelOpen && !_workspacePanelAnimationTimer.Enabled;
        // Keep at least one menu row above the bottom toolbar, even at maximum timeline height.
        const int flyoutRowHeight = Theme.IconButtonSize + 2 * Theme.GapXs + 2;
        _timeline.MaximumContentHeight = () => Math.Min(
            body.ClientSize.Height - (_timeline.Height - _timeline.ContentHeight) - 148,
            _timeline.ContentHeight + stagePanel.ClientSize.Height
                - (_stage.Top + (ToolPaletteOnLeft ? 0 : _toolPalette.Height) + ScaleResponsive(flyoutRowHeight, DeviceDpi / 96d)));
        _timeline.HeightResizeStarted += (_, _) =>
        {
            _stage.DeferResizePaint = true;
            if (TimelineHeightResizeActive && !_postWorkspace && !_enterPlaybackViewActive)
                _stage.BeginProportionalHeightResize(_timeline.Height - _timeline.MinimumSize.Height);
            HideToolFlyouts();
        };
        // WM_MOUSEMOVE has priority over WM_PAINT. Present the coalesced size
        // once docking has settled, even if the pointer never pauses.
        _timeline.HeightResizeApplied += () =>
        {
            if (_stage.HeightResizeCapacity > 0 && _stage.Visible) _stage.Update();
        };
        _timeline.HeightResizeCompleted += changed =>
        {
            if (changed)
            {
                if (_postWorkspace) _postTimelineRatio = _timeline.ContentHeight / (double)Math.Max(1, ClientSize.Height);
                else _timelinePanelPreferredHeight = _timeline.ContentHeight;
                _timelinePanelExpandedHeight = _timeline.ContentHeight;
            }
            try
            {
                RefreshWorkspaceNavigationLayout();
                LayoutToolPalette();
            }
            finally
            {
                _stage.EndProportionalHeightResize();
                _stage.DeferResizePaint = false;
            }
            if (_postWorkspace) ResizePostPreview();
            UpdateStatusBar();
            _stage.Invalidate();
            RefreshShotPreview();
        };
        SetTimelinePanelHeight(_timelinePanelExpandedHeight);
        body.Controls.Add(_timeline);
        // Docked surfaces resolve from the last child backwards, so the inspector keeps the full
        // right column and the timeline band is laid out first from the remaining width. The strip
        // therefore ends at the side panels instead of running under them, and follows the column
        // whenever either panel or the window changes width.
        body.Controls.SetChildIndex(vaultDrawer, 0);
        body.Controls.SetChildIndex(stagePanel, 1);
        body.Controls.SetChildIndex(_workspaceHeader, 2);
        body.Controls.SetChildIndex(_timeline, 3);
        body.Controls.SetChildIndex(_inspectorHost, 4);
        LayoutToolPalette();
        BuildStatusBar();
        Controls.Add(_statusBar);
    }

    /// <summary>
    /// Zooms whichever camera presents the current view. Basic Drawing and the 2D Front scene view
    /// zoom the 2D drawing camera; every reference-projected view (3D scenes, side/top directions and
    /// the Shots workspace) zooms the reference camera. The three workspaces keep independent zoom,
    /// so dispatching matters: without it the toolbar buttons would silently do nothing in 3D.
    /// </summary>
    private void ZoomActiveView(float factor)
    {
        if (!float.IsFinite(factor) || factor <= 0f) return;
        BeginTransientViewNavigation(_stage.BrushTipCursorVisible ? _stage.BrushTipCursorScreen : null);
        if (_stage.RendersReferenceProjection)
        {
            _stage.ZoomReferenceCamera(factor);
            return;
        }

        _stage.ZoomAt(new Point(_stage.Width / 2, _stage.Height / 2), factor, interactivePreview: true);
    }

    private void BuildEraserOptionsStrip(Panel metrics)
    {
        _eraserOptionsStrip.BackColor = Theme.Top;
        _eraserOptionsStrip.FlowDirection = FlowDirection.LeftToRight;
        _eraserOptionsStrip.WrapContents = false;
        _eraserOptionsStrip.Padding = Padding.Empty;
        _eraserOptionsStrip.Margin = Padding.Empty;
        _eraserOptionsStrip.Visible = false;
        _eraserOptionsStrip.Controls.Add(_eraseStrokeOption);
        _eraserOptionsStrip.Controls.Add(_eraseFillOption);
        _eraseStrokeOption.CheckedChanged += (_, _) => ApplyEraserOptions();
        _eraseFillOption.CheckedChanged += (_, _) => ApplyEraserOptions();
        metrics.Controls.Add(_eraserOptionsStrip);

        SyncEraserOptions();
    }

    private void ApplyEraserOptions()
    {
        if (_syncingEraserOptions) return;
        _drawSettings.EraseLines = _eraseStrokeOption.Checked;
        _drawSettings.EraseFills = _eraseFillOption.Checked;
        _drawSettings.NotifyChanged();
    }

    private void SyncEraserOptions()
    {
        _syncingEraserOptions = true;
        _eraseStrokeOption.Checked = _drawSettings.EraseLines;
        _eraseFillOption.Checked = _drawSettings.EraseFills;
        _syncingEraserOptions = false;
    }

    private void UpdateEraserOptionsPresentation()
    {
        var visible = _tool == ToolMode.Eraser
            && (IsDrawingWorkspaceContext || IsSceneMaskEditing() || IsSceneDrawingContext());
        _eraserOptionsStrip.Visible = visible;
        if (visible) _eraserOptionsStrip.BringToFront();
        SyncEraserOptions();
    }

    private void BuildMainMenu()
    {
        _mainMenu.Items.Clear();
        _menuBar.Items.Clear();
        var newProject = new ToolStripMenuItem("New") { Tag = ShortcutCommandIds.NewProject };
        newProject.Click += (_, _) => CreateNewProjectFromCommand();
        var openProject = new ToolStripMenuItem("Open") { Tag = ShortcutCommandIds.OpenProject };
        openProject.Click += (_, _) => OpenProjectFromDialog();
        var flashVisualBridge = new ToolStripMenuItem("Create Flash Visual Bridge");
        flashVisualBridge.Click += (_, _) => PrepareFlashVisualBridgeFromDialog();
        var importSvg = new ToolStripMenuItem("Import SVG");
        importSvg.Click += (_, _) => ImportSvgFromDialog();
        var importImage = new ToolStripMenuItem("Import Image");
        importImage.Click += (_, _) => ImportImageAsset();
        var saveProject = new ToolStripMenuItem("Save") { Tag = ShortcutCommandIds.SaveProject };
        saveProject.Click += (_, _) => SaveProject();
        var saveProjectAs = new ToolStripMenuItem("Save As") { Tag = ShortcutCommandIds.SaveProjectAs };
        saveProjectAs.Click += (_, _) => SaveProjectAs();
        var renameProject = new ToolStripMenuItem("Rename");
        renameProject.Click += (_, _) => BeginProjectTitleEdit();
        // Match the document panel's wording so this is not mistaken for the app-wide Settings dialog.
        var canvasSettings = new ToolStripMenuItem("Canvas & background…");
        canvasSettings.Click += (_, _) => ShowCanvasSettings();
        var settings = new ToolStripMenuItem("Settings");
        settings.Tag = "menu.settings";
        var acknowledgements = new ToolStripMenuItem("Acknowledgements");
        acknowledgements.Click += (_, _) => ShowAcknowledgements();
        settings.Click += (_, _) => ShowSettings();
        var releaseNotes = new ToolStripMenuItem("Release Notes");
        releaseNotes.Click += (_, _) => ShowReleaseNotes();

        ToolStripMenuItem Root(string text) => new(text)
        {
            DropDown = new AnimatedContextMenuStrip(),
            Font = _menuBar.Font,
            Padding = new Padding(8, 0, 8, 0),
            Overflow = ToolStripItemOverflow.AsNeeded
        };
        ToolStripMenuItem Command(string text, Action action, string? tag = null)
        {
            var item = new ToolStripMenuItem(text);
            if (tag is not null) item.Tag = tag;
            item.Click += (_, _) => action();
            return item;
        }

        var file = Root("File");
        var projectFileItems = new List<ToolStripItem> { newProject, openProject, new ToolStripSeparator(), saveProject, saveProjectAs };
        if (DevelopmentMenuEnabled)
        {
            var saveProjectAsDevelopment = new ToolStripMenuItem("Save Project As Development Folder");
            saveProjectAsDevelopment.Click += (_, _) => SaveProjectAsDevelopmentFolder();
            projectFileItems.Add(saveProjectAsDevelopment);
        }
        projectFileItems.Add(renameProject);
        projectFileItems.Add(new ToolStripSeparator());
        projectFileItems.Add(Command("Export Animation…", ShowAnimationExport));
        projectFileItems.Add(canvasSettings);
        file.DropDownItems.AddRange(projectFileItems.ToArray());

        var edit = Root("Edit");
        edit.DropDownItems.AddRange([
            Command("Undo", () => UndoLastEdit(), ShortcutCommandIds.Undo),
            Command("Redo", () => RedoLastEdit(), ShortcutCommandIds.Redo),
            new ToolStripSeparator(),
            Command("Cut", () => CutSelectedObjects(), ShortcutCommandIds.Cut),
            Command("Copy", () => CopySelectedObjects(), ShortcutCommandIds.Copy),
            Command("Paste", () => PasteCopiedObjects(), ShortcutCommandIds.Paste),
            Command("Delete", () => DeleteSelectedObject(), ShortcutCommandIds.Delete)
        ]);

        var showExtensions = new ToolStripMenuItem("Extensions");

        var view = Root("View");
        view.DropDownItems.AddRange([
            Command("Fit Stage", () => _stage.Fit()),
            new ToolStripSeparator(),
            Command("Properties", ToggleInspectorPanel),
            Command("Timeline", ToggleTimelinePanel),
            Command("Hierarchy", () => _hierarchyWindow?.ToggleFor(this)),
            new ToolStripSeparator(),
            showExtensions
        ]);

        var insert = Root("Insert");
        insert.DropDownItems.AddRange([
            flashVisualBridge, importSvg, importImage,
            new ToolStripSeparator(), Command("Text", () => ActivateTool(ToolMode.Text))]);

        edit.DropDownItems.AddRange([
            new ToolStripSeparator(),
            Command("Break Apart", BreakApartStageSelection, ShortcutCommandIds.BreakApart),
            Command("Group", () => GroupStageSelection(), ShortcutCommandIds.Group),
            Command("Convert to Symbol", () => ConvertStageSelectionToSymbol(), ShortcutCommandIds.ConvertToSymbol),
            Command("Flip Horizontal", () => FlipSelectedDrawingObjects(horizontal: true), ShortcutCommandIds.FlipHorizontal),
            Command("Flip Vertical", () => FlipSelectedDrawingObjects(horizontal: false), ShortcutCommandIds.FlipVertical),
            Command("Fit Bitmap to Canvas", FitSelectedBitmapsToCanvas),
            Command("Bring Forward", () => MoveSelectedDrawingObjectsInStack(1), ShortcutCommandIds.BringForward),
            Command("Send Backward", () => MoveSelectedDrawingObjectsInStack(-1), ShortcutCommandIds.SendBackward),
            new ToolStripSeparator(),
            settings
        ]);

        var control = Root("Control");
        control.DropDownItems.AddRange([
            Command("Play / Pause", TogglePlayback),
            Command("Stop playback", StopPlayback),
            new ToolStripSeparator(),
            Command("Dubbing and Audio Tracks…", ShowDubbingEditor)
        ]);

        var extensions = Root("Extensions");
        PluginStore.Default.InstallBundledPlugins();
        var hasNativePlugins = false;
        QueryNativeExtensionInstalled(ref hasNativePlugins);
        extensions.Available = _applicationSettings.ExtensionsMenuVisible
            ?? (hasNativePlugins || PluginStore.Default.List().Count != 0);
        showExtensions.Checked = extensions.Available;
#if !EXCLUDE_BENCHMARKS
        _libraryVaultPanel.CharactersRequested += ShowCharacterStudio;
        _libraryVaultPanel.SelectingCharacterAssets = () => _characterStudio is { AcceptsSelection: true, Visible: true };
        extensions.DropDownItems.Add(Command("Character Studio", ShowCharacterStudio));
#endif
        extensions.DropDownItems.Add(Command("Plugin Manager…", ShowPluginManager));
        extensions.DropDownItems.Add(Command("Import Extension…", () => ShowExtensionImportDialog(this)));
        AddNativeExtensionCommands(extensions);
        AttachPluginMenu(extensions);

        var help = Root("Help");
        help.DropDownItems.AddRange([releaseNotes, acknowledgements]);
        AddOnlineHelpCommands(help);

        _menuBar.Items.AddRange([file, edit, view, insert, control, extensions, help]);
        showExtensions.Click += (_, _) =>
        {
            extensions.Available = !extensions.Available;
            showExtensions.Checked = extensions.Available;
            _applicationSettings = _applicationSettings with { ExtensionsMenuVisible = extensions.Available };
            ApplicationSettingsStore.TrySave(_applicationSettings);
            LayoutTopBar();
        };
        foreach (var root in _menuBar.Items.OfType<ToolStripMenuItem>())
        {
            root.DropDownOpening += (_, _) =>
            {
                RefreshShortcutMenuDisplay();
                importSvg.Enabled = CanImportSvg();
                importImage.Enabled = CanPlaceImage();
            };
        }
        _menuBar.MenuActivate += (_, _) =>
        {
            RefreshShortcutMenuDisplay();
            importSvg.Enabled = CanImportSvg();
            importImage.Enabled = CanPlaceImage();
        };
    }

    private void RefreshShortcutMenuDisplay()
    {
        var profile = ShortcutProfiles.ResolveProfile(
            _applicationSettings.ActiveShortcutProfileId,
            _applicationSettings.CustomShortcutProfiles);
        foreach (var menu in new ToolStrip[] { _menuBar, _stageContextMenu })
            RefreshItems(menu.Items);
        _timeline.UpdateShortcutDisplay(profile);

        void RefreshItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (item is not ToolStripMenuItem menuItem) continue;
                if (menuItem.Tag is string commandId
                    && ShortcutProfiles.TryGetCommand(commandId, out _))
                    menuItem.ShortcutKeyDisplayString = ShortcutProfiles.FormatCommandGestures(profile, commandId);
                if (menuItem.HasDropDownItems) RefreshItems(menuItem.DropDownItems);
            }
        }
    }

    private bool CanImportSvg()
    {
        var source = IsSceneDrawingAvailable() ? ActiveScene()!.DrawingScene : _scene;
        var layer = source.ActiveLayer;
        var editableDrawingSurface = IsDrawingWorkspaceContext
            || IsSceneMaskEditing() || IsSceneDrawingAvailable();
        return editableDrawingSurface
            && !DrawingToolsBlocked()
            && (IsSceneMaskEditing() || IsSceneDrawingAvailable() || ActiveDrawingObject() is not null)
            && (uint)layer < source.LayerCount
            && source.GetLayerKind(layer) == DrawingLayerKind.Drawing;
    }

    private void ImportSvgFromDialog()
    {
        if (!CanImportSvg()) return;

        using var dialog = new OpenFileDialog
        {
            Title = UiLocalization.T("Import SVG"),
            Filter = $"{UiLocalization.T("SVG files")} (*.svg)|*.svg|{UiLocalization.T("All files")} (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        ImportSvgFile(dialog.FileName, center: null);
    }

    private void ImportSvgFile(string fileName, PointF? center) => ImportSharedSvgFile(fileName, center, null);

    private void ImportSharedSvgFile(string fileName, PointF? center, string? sharedAssetId)
    {
        EnsureSceneDrawingSurface();
        if (!CanImportSvg()) return;
        Cursor = Cursors.WaitCursor;
        VectorSceneSnapshot? snapshot = null;
        string? addedSvgAssetId = null;
        try
        {
            // Fully parse and validate before auto-keyframing or otherwise mutating the scene.
            var imported = ImportedSvgRasterizer.Load(fileName);
            var validationScale = Math.Min(
                1f,
                512f / Math.Max(imported.IntrinsicSize.Width, imported.IntrinsicSize.Height));
            _ = ImportedSvgRasterizer.Rasterize(
                imported.Source,
                Math.Max(1, imported.IntrinsicSize.Width * validationScale),
                Math.Max(1, imported.IntrinsicSize.Height * validationScale));
            if (!CanImportSvg()) return;

            var viewport = _stage.VisibleWorldBounds();
            var placement = center ?? new PointF(
                viewport.Left + viewport.Width * 0.5f,
                viewport.Top + viewport.Height * 0.5f);
            var size = ImportedSvgInitialSize(imported.IntrinsicSize, viewport);
            var svgName = sharedAssetId is null ? ImportedSvgDisplayName(fileName)
                : FindExternalSvgAsset(sharedAssetId)?.Name ?? ImportedSvgDisplayName(fileName);
            var previousSvgAssetIds = _project.ExternalSvgAssets.Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
            var registeredAsset = sharedAssetId is null
                ? RegisterSharedSvgFile(fileName)
                : FindExternalSvgAsset(sharedAssetId);
            if (registeredAsset is null) throw new InvalidDataException("The SVG asset could not be registered.");
            if (!previousSvgAssetIds.Contains(registeredAsset.Id)) addedSvgAssetId = registeredAsset.Id;
            if (sharedAssetId is null)
            {
                var managedPath = ResolveExternalSvgAssetPath(registeredAsset)
                    ?? throw new FileNotFoundException(registeredAsset.Name);
                imported = ImportedSvgRasterizer.Load(managedPath);
                size = ImportedSvgInitialSize(imported.IntrinsicSize, viewport);
            }
            var drawingObject = IsDrawingWorkspaceContext
                ? ActiveDrawingObject()
                : null;
            var renameDrawingObject = ShouldRenameEmptyDrawingObjectForSvgImport(drawingObject);
            snapshot = CreateCanvasMutationSnapshot(affectedLayers: [_scene.ActiveLayer]);
            var objectIndex = _scene.AddImportedSvgObject(
                _scene.ActiveLayer,
                placement,
                size,
                imported.Source,
                svgName);
            if (!_scene.TrySetImportedSvgAsset(objectIndex, registeredAsset.Id))
                throw new InvalidOperationException("The SVG placement could not reference its library asset.");
            PushUndoSnapshot(
                snapshot,
                drawingObject: renameDrawingObject ? drawingObject : null,
                drawingObjectName: renameDrawingObject ? drawingObject?.Name : null);
            SetSelection(objectIndex);
            var drawingObjectRenamed = renameDrawingObject
                && drawingObject is not null
                && _project.TryRenameDrawingObject(drawingObject.Id, svgName);
            if (drawingObjectRenamed) RefreshDrawingObjectAssetPresentation();
            else
            {
                _hierarchyPanel.RefreshScene();
                UpdateInspector();
                _stage.Invalidate();
            }
            if (IsSceneMaskEditing() || IsSceneDrawingContext()) RebuildDrawingObjectUnderlay();
            AppLog.Info($"Imported SVG as one opaque object: {fileName}");
        }
        catch (Exception exception)
        {
            if (snapshot is not null) RestoreCanvasMutationSnapshot(snapshot);
            if (addedSvgAssetId is not null)
            {
                _project.TryRemoveExternalSvgAsset(addedSvgAssetId, out _);
                _libraryVaultPanel.RefreshProjectObjects();
            }
            AppLog.Error($"Unable to import SVG: {fileName}", exception);
            ModernMessageDialog.Show(
                this,
                $"{UiLocalization.T("The SVG could not be imported.")}\r\n\r\n{UiLocalization.TranslateKnownText(exception.Message)}",
                UiLocalization.T("SVG Import"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private static SizeF ImportedSvgInitialSize(SizeF intrinsicSize, RectangleF viewport)
    {
        var naturalWidth = (double)intrinsicSize.Width * VectorUnits.UnitsPerPixel;
        var naturalHeight = (double)intrinsicSize.Height * VectorUnits.UnitsPerPixel;
        var maximumWidth = Math.Max(1d, viewport.Width * 0.7d);
        var maximumHeight = Math.Max(1d, viewport.Height * 0.7d);
        var scale = Math.Min(1d, Math.Min(maximumWidth / naturalWidth, maximumHeight / naturalHeight));
        return new SizeF(
            Math.Max(1f, (float)Math.Min(maximumWidth, naturalWidth * scale)),
            Math.Max(1f, (float)Math.Min(maximumHeight, naturalHeight * scale)));
    }

    internal static bool ShouldRenameEmptyDrawingObjectForSvgImport(
        DrawingObjectDefinition? drawingObject)
    {
        return drawingObject is not null
            && !drawingObject.IsOpenCanvas
            && drawingObject.Scene.ObjectCount == 0
            && drawingObject.Instances.Count == 0;
    }

    internal static string ImportedSvgDisplayName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).Trim();
        if (name.Length == 0) return "SVG";
        return name.Length <= 80 ? name : name[..80];
    }

    private void ShowReleaseNotes()
    {
        using var dialog = new ReleaseNotesDialog();
        dialog.ShowDialog(this);
    }

    private void ShowAcknowledgements()
    {
        using var dialog = new AcknowledgementsDialog();
        dialog.ShowDialog(this);
    }

    private void ApplyWindowCornerStyle(WindowCornerStyle style)
    {
        Theme.ConfigureCornerStyle(style);
    }

    private void ShowSettings()
    {
        using var dialog = new SettingsDialog(
            _applicationSettings.ActiveShortcutProfileId,
            _applicationSettings.CustomShortcutProfiles,
            _applicationSettings.Language,
            _applicationSettings.ColorTheme,
            _applicationSettings.ThemeHueDegrees,
            _applicationSettings.ThemeSaturationPercent,
            _applicationSettings.ThemeBrightnessPercent,
            _applicationSettings.AccentHueDegrees,
            _applicationSettings.AccentSaturationPercent,
            _applicationSettings.AccentBrightnessPercent,
            _applicationSettings.FreeTransformShiftProportionalEnabled,
            _applicationSettings.SimpleSelectionHighlightEnabled,
            _applicationSettings.WindowCornerStyle,
            _applicationSettings.Experimental3DEnabled);
        dialog.SelectedStartupScreen = _applicationSettings.StartupScreen;
        dialog.ExperimentalSceneLightingEnabled = _applicationSettings.ExperimentalSceneLightingEnabled;
        dialog.NavigationPreviewEnabled = _applicationSettings.NavigationPreviewEnabled;
        dialog.ImageImportAutoPlaceLimit = _applicationSettings.ImageImportAutoPlaceLimit;
        dialog.SetWorkspaceColor(Color.FromArgb(_applicationSettings.WorkspaceColorArgb));
        dialog.SymbolEditingVeilOpacityPercent = _applicationSettings.SymbolEditingVeilOpacityPercent;
        dialog.SetTimelineExposureColor(_applicationSettings.TimelineExposureColorMode,
            Color.FromArgb(_applicationSettings.TimelineExposureColorArgb));
        dialog.ShowExposureOutline = _applicationSettings.TimelineExposureOutlineVisible;
        dialog.SetCodexSettings(_applicationSettings, AppHost.Current?.CodexBridgeStatus ?? "Stopped");
        dialog.SetSelectionSettings(_applicationSettings.SelectionArrows);
        dialog.SetMarqueeBorder(_applicationSettings.MarqueeBorderDashed);
        using var previewTimer = new System.Windows.Forms.Timer { Interval = 60 };
        void PreviewCorners(object? sender, EventArgs e) => ApplyWindowCornerStyle(dialog.SelectedWindowCornerStyle);
        void PreviewWorkspace(object? sender, EventArgs e) => PreviewWorkspaceColor(dialog.SelectedWorkspaceColor);
        void PreviewExposure(object? sender, EventArgs e) =>
            _timeline.SetExposureAppearance(dialog.SelectedExposureColorMode, dialog.SelectedExposureColor, dialog.ShowExposureOutline);
        void ApplyDraftTheme()
        {
            ApplyThemePreview(dialog.SelectedColorTheme,
                dialog.SelectedThemeHueDegrees, dialog.SelectedThemeSaturationPercent, dialog.SelectedThemeBrightnessPercent,
                dialog.SelectedAccentHueDegrees, dialog.SelectedAccentSaturationPercent, dialog.SelectedAccentBrightnessPercent,
                dialog);
        }
        previewTimer.Tick += (_, _) => { previewTimer.Stop(); ApplyDraftTheme(); };
        void PreviewTheme(object? sender, EventArgs e)
        {
            if (!previewTimer.Enabled) previewTimer.Start();
        }
        dialog.SaveRequested = SavePanelSettings;
        dialog.CornerPreviewChanged += PreviewCorners;
        dialog.ThemePreviewChanged += PreviewTheme;
        dialog.WorkspaceColorPreviewChanged += PreviewWorkspace;
        dialog.TimelineExposurePreviewChanged += PreviewExposure;
        try { dialog.ShowDialog(this); }
        finally
        {
            previewTimer.Stop();
            dialog.ThemePreviewChanged -= PreviewTheme;
            dialog.CornerPreviewChanged -= PreviewCorners;
            dialog.WorkspaceColorPreviewChanged -= PreviewWorkspace;
            dialog.TimelineExposurePreviewChanged -= PreviewExposure;
            // Appearance previews roll back to the last successfully saved preferences.
            ApplyWindowCornerStyle(_applicationSettings.WindowCornerStyle);
            PreviewWorkspaceColor(Color.FromArgb(_applicationSettings.WorkspaceColorArgb));
            _timeline.SetExposureAppearance(_applicationSettings.TimelineExposureColorMode,
                Color.FromArgb(_applicationSettings.TimelineExposureColorArgb), _applicationSettings.TimelineExposureOutlineVisible);
            ApplyThemePreview(_applicationSettings.ColorTheme,
                _applicationSettings.ThemeHueDegrees, _applicationSettings.ThemeSaturationPercent, _applicationSettings.ThemeBrightnessPercent,
                _applicationSettings.AccentHueDegrees, _applicationSettings.AccentSaturationPercent, _applicationSettings.AccentBrightnessPercent);
        }
    }
    private void ApplyThemePreview(
        ApplicationColorTheme colorTheme,
        int themeHueDegrees,
        int themeSaturationPercent,
        int themeBrightnessPercent,
        int accentHueDegrees,
        int accentSaturationPercent,
        int accentBrightnessPercent,
        Control? previewDialog = null)
    {
        themeHueDegrees = ApplicationSettingsStore.NormalizeHueDegrees(themeHueDegrees);
        themeSaturationPercent = ApplicationSettingsStore.NormalizeSaturationPercent(themeSaturationPercent);
        themeBrightnessPercent = ApplicationSettingsStore.NormalizeBrightnessPercent(themeBrightnessPercent);
        accentHueDegrees = ApplicationSettingsStore.NormalizeHueDegrees(accentHueDegrees);
        accentSaturationPercent = ApplicationSettingsStore.NormalizeSaturationPercent(accentSaturationPercent);
        accentBrightnessPercent = ApplicationSettingsStore.NormalizeBrightnessPercent(accentBrightnessPercent);
        if (Theme.ColorTheme == colorTheme
            && Theme.ThemeHueDegrees == themeHueDegrees
            && Theme.ThemeSaturationPercent == themeSaturationPercent
            && Theme.ThemeBrightnessPercent == themeBrightnessPercent
            && Theme.AccentHueDegrees == accentHueDegrees
            && Theme.AccentSaturationPercent == accentSaturationPercent
            && Theme.AccentBrightnessPercent == accentBrightnessPercent)
        {
            return;
        }

        var previousPalette = Theme.CurrentPalette;
        Theme.ConfigureColorAdjustments(
            colorTheme,
            themeHueDegrees,
            themeSaturationPercent,
            themeBrightnessPercent,
            accentHueDegrees,
            accentSaturationPercent,
            accentBrightnessPercent);
        Theme.RefreshControlTree(this, previousPalette);
        LayoutInspectorCategoryRail();
        if (_hierarchyWindow is { IsDisposed: false })
            Theme.RefreshControlTree(_hierarchyWindow, previousPalette);
        if (previewDialog is not null && !previewDialog.IsDisposed)
        {
            Theme.RefreshControlTree(previewDialog, previousPalette);
        }
    }

    private void PreviewWorkspaceColor(Color color)
    {
        color = Color.FromArgb(255, color.R, color.G, color.B);
        if (_stage.BackColor.ToArgb() != color.ToArgb())
        {
            _stage.BackColor = color;
            _stage.Invalidate();
        }
    }

    private void PersistTimelineFrameWidth()
    {
        var width = _timeline.FrameWidth;
        if (_applicationSettings.TimelineFrameWidth == width) return;
        _applicationSettings = _applicationSettings with { TimelineFrameWidth = width };
        if (!ApplicationSettingsStore.TrySave(_applicationSettings))
        {
            AppLog.Warn("The timeline frame width could not be saved; the current session will keep the selected width.");
        }
    }

    private void PersistTimelineFrameHeight()
    {
        var preset = _timeline.FrameHeightPreset;
        if (_applicationSettings.TimelineFrameHeight == preset) return;
        _applicationSettings = _applicationSettings with { TimelineFrameHeight = preset };
        if (!ApplicationSettingsStore.TrySave(_applicationSettings))
        {
            AppLog.Warn("The timeline frame height could not be saved; the current session will keep the selected height.");
        }
    }

    private void PersistTimelineAutoKeyframe()
    {
        var enabled = _timeline.AutoKeyframeEnabled;
        if (_applicationSettings.TimelineAutoKeyframeEnabled == enabled) return;
        _applicationSettings = _applicationSettings with { TimelineAutoKeyframeEnabled = enabled };
        if (!ApplicationSettingsStore.TrySave(_applicationSettings))
        {
            AppLog.Warn("The timeline auto-keyframe setting could not be saved; the current session will keep the selected value.");
        }
    }

    private static WindowChromeButton CreateWindowButton(WindowChromeButtonKind kind, string name)
    {
        return new WindowChromeButton(kind)
        {
            Top = 12,
            BackColor = Theme.App,
            AccessibleName = name
        };
    }

    private static void PositionWindowChromeButtons(
        Control top,
        int rowHeight,
        Control restart,
        Control minimize,
        Control maximize,
        Control close)
    {
        var buttonTop = Math.Max(0, (rowHeight - close.Height) / 2);
        close.Left = top.ClientSize.Width - close.Width - 8;
        maximize.Left = close.Left - maximize.Width - 2;
        minimize.Left = maximize.Left - minimize.Width - 2;
        restart.Left = minimize.Left - restart.Width - 2;
        close.Top = buttonTop;
        maximize.Top = buttonTop;
        minimize.Top = buttonTop;
        restart.Top = buttonTop;
    }

    private static void PositionTopPlaybackFpsControls(
        int rowHeight,
        Control restart,
        Control label,
        Control input)
    {
        var controlTop = Math.Max(0, (rowHeight - input.Height) / 2);
        input.Left = restart.Left - input.Width - 14;
        input.Top = controlTop;
        label.Left = input.Left - label.Width - 4;
        label.Top = controlTop;
    }

    private void ToggleInspectorPanel()
    {
        if (_postWorkspace) return;
        _inspectorPanelOpen = !_inspectorPanelOpen;
        BeginWorkspacePanelAnimation();
    }

    private void ToggleTimelinePanel()
    {
        if (_postWorkspace) return;
        _timelinePanelOpen = !_timelinePanelOpen;
        BeginWorkspacePanelAnimation();
    }

    private void BeginWorkspacePanelAnimation()
    {
        _timeline.EndHeightResize(canceled: true);
        if (_inspectorPanelOpen) _inspectorHost.Visible = true;
        if (_timelinePanelOpen) _timeline.Visible = true;
        _inspectorPanelAnimationFromWidth = _inspectorHost.Width;
        _inspectorPanelAnimationToWidth = _inspectorPanelOpen ? _inspectorPanelExpandedWidth : 0;
        _timelinePanelAnimationFromHeight = _timeline.ContentHeight;
        _timelinePanelAnimationToHeight = _timelinePanelOpen
            ? Math.Max(_timelinePanelMinimumSize.Height, _timelinePanelExpandedHeight)
            : 0;
        if (_timelinePanelAnimationFromHeight != _timelinePanelAnimationToHeight)
        {
            _timeline.SetDockMinimumSize(new Size(_timelinePanelMinimumSize.Width, 0));
        }
        _workspacePanelAnimationStartedTimestamp = Stopwatch.GetTimestamp();
        var inspectorDistance = Math.Abs(
            _inspectorPanelAnimationToWidth - _inspectorPanelAnimationFromWidth)
            / (double)Math.Max(1, _inspectorPanelExpandedWidth);
        var timelineDistance = Math.Abs(
            _timelinePanelAnimationToHeight - _timelinePanelAnimationFromHeight)
            / (double)Math.Max(1, _timelinePanelExpandedHeight);
        var distance = Math.Max(inspectorDistance, timelineDistance);
        _workspacePanelAnimationDurationMilliseconds = Math.Max(
            60,
            WorkspacePanelAnimationMilliseconds * distance);
        UpdateWorkspacePanelButtonStyles();
        if (!UiMotion.AnimationsEnabled || distance <= 0.0001)
        {
            CompleteWorkspacePanelAnimation();
            return;
        }

        _workspacePanelAnimationTimer.Start();
    }

    private void TickWorkspacePanelAnimation()
    {
        if (!UiMotion.AnimationsEnabled)
        {
            CompleteWorkspacePanelAnimation();
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(_workspacePanelAnimationStartedTimestamp).TotalMilliseconds;
        var progress = Math.Clamp(elapsed / _workspacePanelAnimationDurationMilliseconds, 0, 1);
        var inspectorWidth = ResolveWorkspacePanelAnimationValue(
            _inspectorPanelAnimationFromWidth,
            _inspectorPanelAnimationToWidth,
            progress);
        var timelineHeight = ResolveWorkspacePanelAnimationValue(
            _timelinePanelAnimationFromHeight,
            _timelinePanelAnimationToHeight,
            progress);
        var body = _inspectorHost.Parent;
        SuspendLayout();
        body?.SuspendLayout();
        try
        {
            if (_inspectorHost.Width != inspectorWidth) _inspectorHost.Width = inspectorWidth;
            SetTimelinePanelHeight(timelineHeight);
        }
        finally
        {
            body?.ResumeLayout(performLayout: true);
            ResumeLayout(performLayout: true);
        }

        if (progress >= 1) CompleteWorkspacePanelAnimation();
    }

    internal static int ResolveWorkspacePanelAnimationValue(int from, int to, double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        var eased = 1 - Math.Pow(1 - progress, 3);
        return (int)Math.Round(from + (to - from) * eased);
    }

    private void CompleteWorkspacePanelAnimation()
    {
        _workspacePanelAnimationTimer.Stop();
        _inspectorHost.Width = _inspectorPanelOpen ? _inspectorPanelExpandedWidth : 0;
        SetTimelinePanelHeight(_timelinePanelOpen ? _timelinePanelExpandedHeight : 0);
        if (_timelinePanelOpen) _timeline.SetDockMinimumSize(_timelinePanelMinimumSize);
        _inspectorHost.Visible = _inspectorPanelOpen;
        _timeline.Visible = _timelinePanelOpen;
        UpdateShotDirectorWorkspace();
        UpdateWorkspacePanelButtonStyles();
        _stage.Invalidate();
    }

    private void UpdateWorkspacePanelButtonStyles()
    {
        if (_propertiesPanelButton is not null)
        {
            UpdateToolbarTogglePresentation(_propertiesPanelButton, _inspectorPanelOpen, "Properties panel");
        }
        if (_timelinePanelButton is not null)
        {
            UpdateToolbarTogglePresentation(_timelinePanelButton, _timelinePanelOpen, "Timeline panel");
        }
    }

    private static void UpdateToolbarTogglePresentation(SvgIconButton button, bool active, string name)
    {
        Theme.StyleToolbarButton(button, active);
        button.AccessibleRole = AccessibleRole.CheckButton;
        button.AccessibleDescription = $"{UiLocalization.T(name)} {UiLocalization.T(active ? "Visible" : "Hidden")}";
    }

    private void ToggleVaultDrawer()
    {
        if (_postWorkspace) return;
        if (_vaultDrawer is null) return;
        _vaultDrawerOpen = !_vaultDrawerOpen;
        HideToolFlyouts();
        if (_vaultDrawerOpen)
        {
            if (!_vaultDrawer.Visible) _vaultDrawerVisibleWidth = 0;
            ApplyVaultDrawerClip();
            // Becoming visible refreshes the panel once; reversals keep it visible.
            if (_vaultDrawer.Visible) _libraryVaultPanel.RefreshProjectObjects();
            else _vaultDrawer.Visible = true;
            _vaultDrawer.BringToFront();
            if (_vaultButton is not null) UpdateToolbarTogglePresentation(_vaultButton, active: true, name: "Vault");
        }
        else if (_vaultButton is not null)
        {
            UpdateToolbarTogglePresentation(_vaultButton, active: false, name: "Vault");
        }

        _vaultDrawerAnimationFromWidth = _vaultDrawerVisibleWidth;
        _vaultDrawerAnimationToWidth = _vaultDrawerOpen ? _vaultDrawerExpandedWidth : 0;
        _vaultDrawerAnimationStartedTimestamp = Stopwatch.GetTimestamp();
        var distance = Math.Abs(_vaultDrawerAnimationToWidth - _vaultDrawerAnimationFromWidth);
        _vaultDrawerAnimationDurationMilliseconds = Math.Max(
            48,
            VaultDrawerAnimationMilliseconds * distance / Math.Max(1, _vaultDrawerExpandedWidth));
        if (!UiMotion.AnimationsEnabled || distance == 0)
        {
            CompleteVaultDrawerAnimation();
            return;
        }

        _vaultDrawerTimer.Start();
    }

    private void TickVaultDrawer()
    {
        if (_vaultDrawer is null)
        {
            _vaultDrawerTimer.Stop();
            return;
        }
        if (!UiMotion.AnimationsEnabled)
        {
            CompleteVaultDrawerAnimation();
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(_vaultDrawerAnimationStartedTimestamp).TotalMilliseconds;
        var progress = Math.Clamp(elapsed / _vaultDrawerAnimationDurationMilliseconds, 0, 1);
        if (progress >= 1)
        {
            CompleteVaultDrawerAnimation();
            return;
        }

        var visibleWidth = ResolveWorkspacePanelAnimationValue(
            _vaultDrawerAnimationFromWidth, _vaultDrawerAnimationToWidth, progress);
        if (_vaultDrawerVisibleWidth == visibleWidth) return;
        _vaultDrawerVisibleWidth = visibleWidth;
        ApplyVaultDrawerClip();
    }

    private void CompleteVaultDrawerAnimation()
    {
        if (_vaultDrawer is null) return;
        _vaultDrawerVisibleWidth = _vaultDrawerOpen ? _vaultDrawerExpandedWidth : 0;
        ApplyVaultDrawerClip();
        if (!_vaultDrawerOpen)
        {
            _vaultDrawer.Visible = false;
            var previousRegion = _vaultDrawer.Region;
            if (previousRegion is not null) _vaultDrawer.Region = null;
            _vaultDrawerAppliedClip = null;
            previousRegion?.Dispose();
        }
        _vaultDrawerTimer.Stop();
    }

    /// <summary>Space between a card's hairline and its content, so the frame stays visible.</summary>
    private static int WorkbenchCardPadding(Control control) =>
        Math.Max(0, (int)Math.Round(4 * control.DeviceDpi / 96.0));

    /// <summary>Hairline thickness of a card frame.</summary>
    private const int WorkbenchCardFrame = 1;

    /// <summary>
    /// Inset a host applies to its docked children so their square corners never reach the card's
    /// rounded outline. Region clipping is avoided because antialiased corners then turn jagged.
    /// </summary>
    private static int WorkbenchCardInset(Control host) =>
        Theme.WorkbenchGap + WorkbenchCardFrame + WorkbenchCardPadding(host);

    private static Rectangle WorkbenchCardBounds(Control host)
    {
        const int gutter = Theme.WorkbenchGap;
        return new Rectangle(
            gutter, gutter,
            Math.Max(0, host.ClientSize.Width - gutter * 2),
            Math.Max(0, host.ClientSize.Height - gutter * 2));
    }

    private bool TimelineHeightResizeActive => _timeline.HeightResizeActive;

    private void SetTimelinePanelHeight(int height) => _timeline.SetContentHeight(height);

    /// <summary>
    /// Vault opens from the left. Limit its height only where it would cover the tool strip.
    /// </summary>
    private void LayoutVaultDrawer()
    {
        if (_switchingWorkspace || _postWorkspace || _vaultDrawer is not { Parent: { } host } vaultDrawer
            || _stage.Parent is not { } stagePanel) return;
        var left = stagePanel.Left + stagePanel.Padding.Left;
        var top = stagePanel.Top + _stage.Top;
        var width = Math.Max(1, _vaultDrawerExpandedWidth - stagePanel.Padding.Left);
        var bottom = stagePanel.ClientSize.Height - stagePanel.Padding.Bottom;
        if (_toolPalette.Visible && ToolPaletteOnLeft)
        {
            var reserved = _toolPalette.Width + ScaleResponsive(16, _toolPalette.DeviceDpi / 96d);
            width = Math.Clamp(stagePanel.ClientSize.Width - stagePanel.Padding.Horizontal - reserved, 1, width);
        }
        else if (_toolPalette.Visible && _toolPalette.Left < stagePanel.Padding.Left + width)
            bottom = Math.Min(bottom, _toolPalette.Top);
        var height = Math.Max(0, bottom - _stage.Top);
        if (vaultDrawer.Left != left || vaultDrawer.Top != top
            || vaultDrawer.Width != width || vaultDrawer.Height != height)
            vaultDrawer.SetBounds(left, top, width, height);
        ApplyVaultDrawerClip();
    }

    private void ApplyVaultDrawerClip()
    {
        if (_vaultDrawer is null) return;
        if (ToolPaletteOnLeft && _toolPalette.Visible && _toolPalette.Parent is Control host)
        {
            var left = VerticalPaletteLeft(host);
            if (_toolPalette.Left != left)
            {
                _toolPalette.Left = left;
                LayoutVisibleToolFlyouts();
            }
        }
        var visibleWidth = Math.Clamp(_vaultDrawerVisibleWidth, 0, _vaultDrawerExpandedWidth);
        Rectangle? clip = visibleWidth < _vaultDrawerExpandedWidth
            ? new Rectangle(0, 0, Math.Min(visibleWidth, _vaultDrawer.ClientSize.Width),
                _vaultDrawer.ClientSize.Height)
            : null;
        if (_vaultDrawerAppliedClip == clip
            && (_vaultDrawer.Region is not null) == clip.HasValue) return;

        var nextRegion = clip is { } bounds ? new Region(bounds) : null;
        var previousRegion = _vaultDrawer.Region;
        _vaultDrawer.Region = nextRegion;
        _vaultDrawerAppliedClip = clip;
        previousRegion?.Dispose();
    }

    private void RegisterWindowDrag(Control control)
    {
        control.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || WindowState == FormWindowState.Minimized) return;
            ReleaseCapture();
            SendMessage(Handle, WmNcLeftButtonDown, HtCaption, 0);
        };
        control.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ToggleMaximized();
        };
    }

    private void ToggleMaximized()
    {
        if (WindowState == FormWindowState.Maximized)
        {
            WindowState = FormWindowState.Normal;
        }
        else
        {
            ApplyMaximizedBounds();
            WindowState = FormWindowState.Maximized;
        }

        UpdateWindowChromeState();
    }

    private void UpdateWindowChromeState()
    {
        if (_maximizeButton is null) return;
        var maximized = WindowState == FormWindowState.Maximized;
        var kind = maximized
            ? WindowChromeButtonKind.Restore
            : WindowChromeButtonKind.Maximize;
        if (_maximizeButton.Kind != kind)
        {
            _maximizeButton.Kind = kind;
            _maximizeButton.AccessibleName = maximized ? "Restore" : "Maximize";
            _maximizeButton.Invalidate();
        }
        Padding = maximized ? Padding.Empty : new Padding(1);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.Style |= WsCaption | WsThickFrame | WsSysMenu | WsMinimizeBox | WsMaximizeBox;
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ConfigureCornerStyle(_applicationSettings.WindowCornerStyle);
        Theme.RegisterCornerStyles(this);
        Theme.ApplyWindowCorners(this);
        InitializeResolutionAwareWindow();
        if (_playing) StartPlaybackScheduler();
        ApplyMaximizedBounds();
        if (!_altEyedropperFilterAttached)
        {
            Application.AddMessageFilter(this);
            _altEyedropperFilterAttached = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_flashImportCancellation is not null && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _closeAfterFlashImport = true;
            _flashImportCancellation.Cancel();
            return;
        }
        CancelReferenceCameraRightLook();
        CancelReferenceCameraKeyboardNavigation();
        if (!CommitTextEdit())
        {
            e.Cancel = true;
            return;
        }
        if (!_restartRequested && !_closingAfterPreview && e.CloseReason == CloseReason.UserClosing)
        {
            FinishProjectTabInteraction();
            if (!TryCloseAllProjectTabs())
            {
                e.Cancel = true;
                return;
            }
        }
        else CompleteFillEdgeBezierSessionForContextChange();

        CancelRandomFracturePreview();
        StopPlayback();
        if (!_previewTask.IsCompleted && e.CloseReason == CloseReason.UserClosing)
        {
            // Keep the UI loop alive until the last frame read and cache cleanup finish.
            e.Cancel = true;
            _ = CloseAfterPreviewAsync();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_altEyedropperFilterAttached)
            {
                Application.RemoveMessageFilter(this);
                _altEyedropperFilterAttached = false;
            }

            CancelRandomFracturePreview();
            ClearSymbolEditingSession();
            StopShotPreviewScheduler();
            _dubbingPlayer.Dispose();
            _dubbingWarning?.Dispose();
            StopPlaybackScheduler();
            EndPlaybackTimerResolution();
            StopPlaybackCompositionPreload();
            ClearPreparedWorkspaceFrames();
            PersistTimelineFrameWidth();
            PersistTimelineFrameHeight();
            _shapeFlyoutHideTimer.Dispose();
            _lineFlyoutHideTimer.Dispose();
            _selectionToolGroup.HideTimer.Dispose();
            _lassoToolGroup?.HideTimer.Dispose();
            _transformToolGroup?.HideTimer.Dispose();
            _paintToolGroup.HideTimer.Dispose();
            _vaultDrawerTimer.Dispose();
            _workspacePanelAnimationTimer.Dispose();
            _inspectorTransition?.Dispose();
            _lineDragPreviewTimer.Dispose();
            _viewNavigationIdleTimer.Dispose();
            _textDraftResizeTimer.Dispose();
            _instanceAppearancePreviewTimer.Dispose();
            _referenceCameraKeyboardTimer.Dispose();
            _timer.Dispose();
            _stageContextMenu.Dispose();
            DisposeScene3DContextMenu();
            _mainMenu.Dispose();
            _menuBar.Dispose();
            _hierarchyWindow?.Dispose();
            _previewWindow?.Close();
            _toolTip.Dispose();
            _textEditorOwnedFont?.Dispose();
            _applicationIcon.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ApplyMaximizedBounds()
    {
        if (!IsHandleCreated) return;
        MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmPlaybackTick)
        {
            if (_playbackSchedulerState is { } playback && m.WParam == (IntPtr)playback.Generation)
                playback.RunReservedTick();
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WmDrawingCapture)
        {
            ContinueDrawingCapture(m.WParam);
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WmShotPreviewTick)
        {
            if (_shotPreviewDisplayClock is { } preview && m.WParam == (IntPtr)preview.Generation)
                preview.RunReservedTick();
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WmNcCalcSize)
        {
            if (m.WParam != IntPtr.Zero && m.LParam != IntPtr.Zero && IsZoomed(m.HWnd))
            {
                var clientBounds = Marshal.PtrToStructure<NativeWindowRect>(m.LParam);
                var windowBounds = Rectangle.FromLTRB(clientBounds.Left, clientBounds.Top, clientBounds.Right, clientBounds.Bottom);
                var workingArea = Screen.FromRectangle(windowBounds).WorkingArea;
                clientBounds.Left = Math.Max(clientBounds.Left, workingArea.Left);
                clientBounds.Top = Math.Max(clientBounds.Top, workingArea.Top);
                clientBounds.Right = Math.Min(clientBounds.Right, workingArea.Right);
                clientBounds.Bottom = Math.Min(clientBounds.Bottom, workingArea.Bottom);
                Marshal.StructureToPtr(clientBounds, m.LParam, false);
            }

            m.Result = IntPtr.Zero;
            return;
        }

        if (m.Msg == WmNcHitTest)
        {
            base.WndProc(ref m);
            if (m.Result != (IntPtr)HtClient || WindowState == FormWindowState.Maximized) return;

            var point = PointToClient(GetPointFromLParam(m.LParam));
            var left = point.X <= ResizeGripSize;
            var right = point.X >= ClientSize.Width - ResizeGripSize;
            var top = point.Y <= ResizeGripSize;
            var bottom = point.Y >= ClientSize.Height - ResizeGripSize;

            if (left && top) m.Result = (IntPtr)HtTopLeft;
            else if (right && top) m.Result = (IntPtr)HtTopRight;
            else if (left && bottom) m.Result = (IntPtr)HtBottomLeft;
            else if (right && bottom) m.Result = (IntPtr)HtBottomRight;
            else if (left) m.Result = (IntPtr)HtLeft;
            else if (right) m.Result = (IntPtr)HtRight;
            else if (top) m.Result = (IntPtr)HtTop;
            else if (bottom) m.Result = (IntPtr)HtBottom;
            return;
        }

        if (m.Msg is WmDisplayChange or WmSettingChange)
        {
            base.WndProc(ref m);
            QueueResolutionAwareLayoutRefresh();
            return;
        }

        base.WndProc(ref m);
    }

    bool IMessageFilter.PreFilterMessage(ref Message m)
    {
        // Alt is a system key, so WinForms swallows the matching KeyUp and never reports the held
        // state through OnKeyDown/OnKeyUp. The raw system-key edge is the only reliable place to
        // switch the fill tool into its temporary eyedropper and back. A thread-level filter is
        // required because WM_SYSKEY* goes to the focused window, which is the stage control while
        // the user draws, not this form. The message is never swallowed so Alt+F4, Alt+Tab, and
        // the system menu keep working.
        if (m.Msg is not (WmSysKeyDown or WmSysKeyUp) || (int)m.WParam != VkMenu) return false;
        if (_helloPage is not null || IsDisposed || Disposing || !Visible || !ContainsFocus) return false;

        if (m.Msg == WmSysKeyDown) TryHoldTemporaryEyedropper();
        else ReleaseTemporaryEyedropper();
        return false;
    }

    private static Point GetPointFromLParam(IntPtr lParam)
    {
        var value = lParam.ToInt64();
        return new Point((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeWindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int keyCode);

    private void BuildStatusBar()
    {
        _statusBar.Dock = DockStyle.Bottom;
        _statusBar.SizingGrip = false;
        Theme.StyleStatusStrip(_statusBar);
        _statusBar.Padding = new Padding(12, 4, 12, 4);
        _preparedFramesStatus.Spring = true;
        _preparedFramesStatus.Margin = Padding.Empty;
        _preparedFramesStatus.TextAlign = ContentAlignment.MiddleCenter;
        _statusBar.Items.Add(_renderFpsStatus);
        _statusBar.Items.Add(StatusSeparator());
        _statusBar.Items.Add(_animationFpsStatus);
        if (DrawStatusDiagnosticsEnabled)
        {
            _statusBar.Items.Add(StatusSeparator());
            _statusBar.Items.Add(_drawStatus);
        }
        _statusBar.Items.Add(_preparedFramesStatus);
        _statusBar.Items.Add(_zoomStatus);
        _statusBar.Items.Add(_timelineFrameStatus);
        UpdateTimelineFrameStatus();
    }

    private static void PaintLeftBorder(Control control)
    {
        control.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, 0, 0, control.Height);
        };
    }

    private static void PaintFullBorder(Control control)
    {
        control.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, control.Width - 1, control.Height - 1);
        };
    }

    // Floating flyout panel: clip to the theme's rounded outline so square
    // corners never leak, then stroke the same rounded path as the border.
    private static void PaintRoundedFlyoutBorder(Control control)
    {
        control.SizeChanged += (_, _) =>
        {
            using var outline = Theme.CreateUiOutline(
                new RectangleF(0, 0, control.Width, control.Height), control.DeviceDpi);
            var oldRegion = control.Region;
            control.Region = new Region(outline);
            oldRegion?.Dispose();
        };
        control.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            Theme.DrawUiRectangle(
                e.Graphics, pen,
                new RectangleF(0.5f, 0.5f, control.Width - 1, control.Height - 1));
        };
    }

    private static void AddField(TableLayoutPanel parent, string label, Control input, int row)
    {
        parent.Controls.Add(FieldLabel(label), 0, row);
        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(0, 3, 0, 3);
        input.MinimumSize = new Size(120, 28);
        parent.Controls.Add(input, 1, row);
    }

    private void BuildDrawingObjectTabs()
    {
        _drawingObjectTabs.SuspendLayout();
        try
        {
            var drawingObject = ActiveDrawingObject();
            if (drawingObject is null)
            {
                _activeDrawingObjectTabButton?.Dispose();
                _activeDrawingObjectTabButton = null;
                _drawingObjectTabButtons.Clear();
            }
            else
            {
                if (_activeDrawingObjectTabButton is null)
                {
                    AddDrawingObjectTab(_activeDrawingObjectIndex);
                }
                var button = _activeDrawingObjectTabButton!;
                if (button is DrawingScopeButton drawingScopeButton)
                    drawingScopeButton.CurrentScope = !drawingObject.IsOpenCanvas;
                if (!Equals(button.Tag, drawingObject.Id))
                {
                    _toolTip.HideTip();
                    button.Tag = drawingObject.Id;
                    _drawingObjectTabButtons.Clear();
                    _drawingObjectTabButtons[drawingObject.Id] = button;
                }
                if (button.Text != drawingObject.Name) button.Text = drawingObject.Name;
                button.AccessibleName = UiLocalization.T(drawingObject.IsOpenCanvas ? "Free Canvas" : "Symbol Canvas");
                button.AccessibleDescription = drawingObject.IsOpenCanvas
                    ? UiLocalization.T("Draw freely; create reusable symbols from selected artwork")
                    : drawingObject.Name;
                var width = button is DrawingScopeButton scopeButton
                    ? scopeButton.PreferredScopeWidth : button.Width;
                if (button.Width != width) button.Width = width;
                if (_drawingObjectTabs.Controls.GetChildIndex(button) != 0)
                    _drawingObjectTabs.Controls.SetChildIndex(button, 0);
            }
            if (_addDrawingObjectTabButton is null) AddNewDrawingObjectButton();
            UpdateSymbolEditingBreadcrumb();
        }
        finally
        {
            _drawingObjectTabs.ResumeLayout(performLayout: true);
        }
        RefreshToolButtons();
    }

    private void AddDrawingObjectTab(int index)
    {
        var drawingObject = _drawingObjects[index];
        var button = new DrawingScopeButton
        {
            Text = drawingObject.Name,
            Height = ScaleDrawingObjectTabMetric(28),
            Margin = new Padding(0, 0, ScaleDrawingObjectTabMetric(10), 0),
            Tag = drawingObject.Id,
            AutoEllipsis = true,
            AccessibleName = drawingObject.Name,
            AccessibleRole = AccessibleRole.ButtonDropDown
        };
        button.Width = button.PreferredScopeWidth;
        button.CurrentScope = !drawingObject.IsOpenCanvas;
        button.Click += (_, _) =>
        {
            ShowDrawingScopeMenu(button);
        };
        button.MouseEnter += (_, _) =>
        {
            var current = _drawingObjects.FirstOrDefault(item => Equals(button.Tag, item.Id));
            if (current is null) return;
            _toolTip.ShowFor(button, UiLocalization.T(current.IsOpenCanvas
                ? "Draw freely; create reusable symbols from selected artwork"
                : "Edit the last active symbol without changing the free canvas"));
        };
        button.MouseLeave += (_, _) => _toolTip.HideTip();
        _activeDrawingObjectTabButton = button;
        _drawingObjectTabButtons[drawingObject.Id] = button;
        _drawingObjectTabs.Controls.Add(button);
    }

    private void AddNewDrawingObjectButton()
    {
        var button = new SvgIconButton(SvgIconKind.Add)
        {
            IsHeaderAction = true,
            Width = ScaleDrawingObjectTabMetric(28),
            Height = ScaleDrawingObjectTabMetric(28),
            Margin = new Padding(ScaleDrawingObjectTabMetric(4), 0, ScaleDrawingObjectTabMetric(6), 0),
            AccessibleName = UiLocalization.T("New Symbol…"),
            AccessibleRole = AccessibleRole.ButtonMenu
        };
        Theme.StyleToolbarButton(button);
        button.Click += (_, _) => ShowNewSymbolMenu(button);
        button.MouseEnter += (_, _) => _toolTip.ShowFor(button, UiLocalization.T("New Symbol…"));
        button.MouseLeave += (_, _) => _toolTip.HideTip();
        _addDrawingObjectTabButton = button;
        _drawingObjectTabs.Controls.Add(button);
    }

    private int ScaleDrawingObjectTabMetric(int logicalPixels) =>
        ScaleResponsive(logicalPixels, Math.Max(1, DeviceDpi) / 96d);

    private void AddScene() => AddSceneFromPanel();

    private void SelectScene(int index) => SelectScenePreservingHistory(index);

    private SceneDefinition? ActiveScene()
    {
        return _activeSceneIndex >= 0 && _activeSceneIndex < _scenes.Count ? _scenes[_activeSceneIndex] : null;
    }

    private bool IsScene3DView()
    {
        return _applicationSettings.Experimental3DEnabled && IsSceneCompositionContext()
            && _stage.ReferenceDimension == SceneDimension.ThreeD;
    }

    private bool IsSceneBuildingContext() => _timeline.Context is SceneDefinition or SceneBlockChunkTimeline;

    private bool IsShotDirectorContext() =>
        IsSceneWorkspaceSelected && IsSceneCompositionContext()
        && (_timeline.BoundTimeline.ActiveTabGroupId == AnimationTimeline.ShotTabGroupId
            || SelectedTimelineShot() is not null);

    private bool IsSceneMaskEditing()
    {
        return IsSceneBuildingContext()
            && ActiveScene()?.FindLayer(ActiveScene()!.ActiveLayerId)?.Kind == SceneLayerKind.Mask;
    }

    private bool IsSceneCompositionContext() => IsSceneBuildingContext() && !IsSceneMaskEditing();

    private bool IsSceneDrawingContext() => IsSceneCompositionContext()
        && ReferenceEquals(_scene, ActiveScene()?.DrawingScene);

    private bool IsEditableDrawingContext() => !IsSceneCompositionContext() || IsSceneDrawingContext();

    private bool IsSceneDrawingAvailable() => IsSceneCompositionContext()
        && !IsShotDirectorContext() && IsScene2DFrontView();

    private bool ShouldUseSceneDrawingSurface(SceneDefinition? scene) => scene is not null
        && (!(IsShotDirectorContext() || _postWorkspace && scene.BlockGrid is not null && scene.Shots.Any(IsSceneShotAllowed))
            || CanPreviewCameraOnBlockDrawingSurface(scene))
        && scene.ActiveMaskScene() is null
        && ActiveSceneViewDimension() == SceneDimension.TwoD
        && _stage.Reference2DViewDirection == ReferenceViewDirection.Front
        && (scene.DrawingScene.ObjectCount > 0 || ReferenceEquals(_scene, scene.DrawingScene));

    private static bool CanPreviewCameraOnBlockDrawingSurface(SceneDefinition scene) =>
        scene.BlockGrid is not null && scene.Instances.Count == 0 && scene.Lights.Count == 0
        // The editable drawing surface has no composition poses for camera parallax.
        && !scene.Shots.Any(shot => UsesShotParallax(shot.Settings)
            || shot.StateKeyframes.Any(keyframe => UsesShotParallax(keyframe.Settings)))
        && !scene.Layers.Any(layer => layer.Kind == SceneLayerKind.Mask || !string.IsNullOrWhiteSpace(layer.MaskLayerId));

    private static bool UsesShotParallax(SceneShotSettings settings) =>
        settings.PinsPlanarRotation && settings.Parallax is { Enabled: true, Strength: > 0 };

    private bool DrawingToolsBlocked()
    {
        if (_timeline.Context is SceneBlockChunkTimeline) return true;
        var source = IsSceneDrawingAvailable() ? ActiveScene()!.DrawingScene : _scene;
        return !IsEditableDrawingContext() && !IsSceneDrawingAvailable()
            || IsShotDirectorContext()
            || IsSceneDrawingContext() && IsSceneReferenceView()
            || IsSceneDrawingAvailable() && source.GetLayerKind(source.ActiveLayer) == DrawingLayerKind.Folder
            || source.IsLayerEffectivelyLocked(source.ActiveLayer);
    }

    private SceneDimension ActiveSceneViewDimension()
    {
        if (!_applicationSettings.Experimental3DEnabled) return SceneDimension.TwoD;
        var scene = ActiveScene();
        if (scene is null) return SceneDimension.TwoD;
        return _sceneViewDimensions.TryGetValue(scene.Id, out var dimension)
            ? dimension
            : scene.Dimension;
    }

    private static bool IsAltPressed()
    {
        return (ModifierKeys & Keys.Alt) == Keys.Alt || (GetKeyState(VkMenu) & 0x8000) != 0;
    }

    private static bool IsShiftPressed()
    {
        return (ModifierKeys & Keys.Shift) == Keys.Shift || (GetKeyState(VkShift) & 0x8000) != 0;
    }

    private static bool IsControlPressed()
    {
        return (ModifierKeys & Keys.Control) == Keys.Control;
    }

    private static bool MouseButtonDown(MouseEventArgs e, MouseButtons button)
    {
        return (e.Button & button) == button;
    }

    private void UpdateSceneSettings(SceneSettingsChangedEventArgs e)
    {
        if (!_applicationSettings.Experimental3DEnabled) return;
        if (e.SceneIndex < 0 || e.SceneIndex >= _scenes.Count) return;
        var scene = _scenes[e.SceneIndex];
        var depth = ActiveSceneViewDimension() == SceneDimension.TwoD && e.Projection == CameraProjection.Perspective
            ? Math.Max(scene.Camera.Depth, 1000)
            : scene.Camera.Depth;
        if (scene.Camera.Projection == e.Projection
            && scene.Camera.Depth.Equals(depth))
        {
            return;
        }

        scene.Camera.Projection = e.Projection;
        scene.Camera.Depth = depth;
        MarkProjectDirty();

        UpdateSceneDimensionButton();
        if (IsSceneWorkspaceSelected)
        {
            _stage.ConfigureReferenceView(
                scene,
                ActiveSceneViewDimension(),
                ReferenceCameraMotion.Animated);
        }
        AppLog.Info($"Updated scene camera: {scene.Name}, {scene.Camera.Projection}");
    }

    private void ToggleSceneDimension()
    {
        if (!_applicationSettings.Experimental3DEnabled) return;
        var scene = ActiveScene();
        if (scene is null || IsSceneMaskEditing()) return;
        // Playback can finish on a scheduler callback before the UI-facing
        // flag is observed. Treat any residual scheduler/Stage/preloader
        // state as active so the dimension switch also repairs that state.
        if (_playing
            || _stage.PlaybackActive
            || _stage.Reference3DPlaybackActive
            || _stage.Reference3DOpticalInteractionPreviewActive
            || _playbackSchedulerState is not null
            || _playbackCompositionPreloader is not null
            || _playbackCompositionSceneActive)
        {
            StopPlayback();
        }
        var dimension = ActiveSceneViewDimension() == SceneDimension.TwoD
            ? SceneDimension.ThreeD
            : SceneDimension.TwoD;
        FinishPointerInteractionForContextChange();
        _sceneViewDimensions[scene.Id] = dimension;
        _project.TrySetSceneDimension(scene.Id, dimension);
        _stage.CompleteReferenceCameraTransition(invalidate: false);
        _stage.ConfigureReferenceView(scene, dimension, ReferenceCameraMotion.Immediate);
        RebuildSceneComposition();
        if (dimension == SceneDimension.ThreeD && _tool is ToolMode.Transform or ToolMode.Distort)
        {
            _tool = ToolMode.Transform3D;
        }
        else if (dimension == SceneDimension.TwoD && _tool == ToolMode.Transform3D)
        {
            _tool = ToolMode.Transform;
        }
        if (_selectionToolGroup.Contains(_tool)) _selectionToolGroup.ActiveTool = _tool;
        if (_transformToolGroup?.Contains(_tool) == true) _transformToolGroup.ActiveTool = _tool;
        RebuildSceneComposition(refreshScenePanels: false);
        UpdateSceneDimensionButton();
        UpdateSpatialTransformPanelState();
        RefreshSceneOpticsInspector();
        RefreshToolButtons();
        ApplyToolCursor();
        UpdateTransformOverlay();
        _stage.Focus();
        AppLog.Info($"Switched scene view: {scene.Name}, {dimension}");
    }

    private void UpdateSceneDimensionButton()
    {
        var scene = ActiveScene();
        var maskEditing = IsSceneMaskEditing();
        var isThreeD = scene is not null
            && !maskEditing
            && ActiveSceneViewDimension() == SceneDimension.ThreeD;
        _sceneDimensionButton.Text = isThreeD ? "3D" : "2D";
        _sceneDimensionButton.Visible = IsSceneWorkspaceSelected && _applicationSettings.Experimental3DEnabled;
        _sceneDimensionButton.Enabled = _applicationSettings.Experimental3DEnabled && scene is not null && !maskEditing;
        _sceneDimensionButton.AccessibleDescription = maskEditing
            ? "Scene masks are edited on the 2D reference plane"
            : isThreeD
            ? "Current scene view is 3D. Activate to switch to 2D"
            : "Current scene view is 2D. Activate to switch to 3D";

        var projection = scene?.Camera.Projection ?? CameraProjection.Orthographic;
        var projectionAvailable = IsSceneWorkspaceSelected
            && _applicationSettings.Experimental3DEnabled
            && scene is not null
            && !maskEditing;
        _sceneProjectionButton.Text = projection == CameraProjection.Perspective
            ? "Perspective"
            : "Orthographic";
        _sceneProjectionButton.Visible = projectionAvailable;
        _sceneProjectionButton.Enabled = projectionAvailable;
        _sceneProjectionButton.AccessibleDescription = UiLocalization.T(
            projection == CameraProjection.Perspective
                ? "Current camera projection is perspective. Activate to switch to orthographic"
                : "Current camera projection is orthographic. Activate to switch to perspective");
        UpdateSceneSpatialControlsVisibility();
    }

    private string SceneProjectionButtonToolTip()
    {
        return UiLocalization.T(ActiveScene()?.Camera.Projection == CameraProjection.Perspective
            ? "Switch to orthographic projection"
            : "Switch to perspective projection");
    }

    private void AddSceneInstanceFromActiveDrawingObject() => AddSceneInstanceFromPanel();

    private void AddDrawingObject()
    {
        if (IsOpenDrawingScope)
        {
            AddOpenCanvasSelectionToSymbol();
            return;
        }
        AddBlankDrawingObject();
    }

    private void RenameDrawingObject(string drawingObjectId)
    {
        var drawingObject = _drawingObjects.FirstOrDefault(item => string.Equals(item.Id, drawingObjectId, StringComparison.Ordinal));
        if (drawingObject is null) return;
        if (!DrawingObjectNameDialog.TryAsk(this, "Rename Symbol", "Symbol name", drawingObject.Name, out var name)) return;
        if (!_project.TryRenameDrawingObject(drawingObjectId, name)) return;

        RefreshDrawingObjectAssetPresentation();
        AppLog.Info($"Renamed symbol: {drawingObject.Name}");
    }

    private void DuplicateDrawingObject(string drawingObjectId)
    {
        if (!_project.TryDuplicateDrawingObject(drawingObjectId, out var duplicate) || duplicate is null) return;

        var index = -1;
        for (var i = 0; i < _drawingObjects.Count; i++)
        {
            if (!ReferenceEquals(_drawingObjects[i], duplicate)) continue;
            index = i;
            break;
        }

        if (index < 0) return;
        SelectDrawingObject(index);
        AppLog.Info($"Duplicated symbol: {duplicate.Name}");
    }

    private void CreateProjectAssetFolder(string parentFolderId)
    {
        if (!DrawingObjectNameDialog.TryAsk(
                this,
                "New Folder",
                "Folder name",
                "Folder",
                out var name)
            || !_project.TryAddAssetFolder(name, parentFolderId, out var folder)
            || folder is null)
        {
            return;
        }

        _libraryVaultPanel.SelectAssetFolder(folder.Id);
        AppLog.Info($"Created project asset folder: {folder.Name}");
    }

    private void BeginProjectTitleEdit()
    {
        if (_projectTitleEditor is null) return;
        _editingProjectTitle = true;
        _projectTitleEditor.Text = _project.Name;
        PositionProjectTitleEditor();
        _projectTitleEditor.Visible = true;
        _projectTitleEditor.BringToFront();
        _topBar?.Invalidate();
        _projectTitleEditor.Focus();
        _projectTitleEditor.SelectAll();
    }

    private void CommitProjectTitleEdit()
    {
        if (!_editingProjectTitle || _projectTitleEditor is null) return;
        var name = _projectTitleEditor.Text.Trim();
        EndProjectTitleEdit();
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, _project.Name, StringComparison.Ordinal)) return;

        _project.Name = name;
        SetProjectDirty(true);
        UpdateProjectTitle();
        AppLog.Info($"Renamed project: {_project.Name}");
    }

    private void CancelProjectTitleEdit()
    {
        if (_projectTitleEditor is null || !_projectTitleEditor.Visible) return;
        EndProjectTitleEdit();
    }

    private void EndProjectTitleEdit()
    {
        if (_projectTitleEditor is null) return;
        // Hiding the focused editor can synchronously raise Leave, even on Escape.
        _editingProjectTitle = false;
        _projectTitleEditor.Visible = false;
        _topBar?.Invalidate();
    }

    private void RenameProjectAssetFolder(string folderId)
    {
        var folder = _project.AssetFolders.FirstOrDefault(item =>
            string.Equals(item.Id, folderId, StringComparison.Ordinal));
        if (folder is null
            || !DrawingObjectNameDialog.TryAsk(
                this,
                "Rename Folder",
                "Folder name",
                folder.Name,
                out var name)
            || !_project.TryRenameAssetFolder(folder.Id, name))
        {
            return;
        }

        _libraryVaultPanel.SelectAssetFolder(folder.Id);
        AppLog.Info($"Renamed project asset folder: {folder.Name}");
    }

    private void DuplicateProjectAssetFolder(string folderId)
    {
        if (!_project.TryDuplicateAssetFolder(folderId, out var duplicate) || duplicate is null) return;

        _libraryVaultPanel.SelectAssetFolder(duplicate.Id);
        AppLog.Info($"Duplicated project asset folder: {duplicate.Name}");
    }

    private void MoveProjectAssetFolder(string folderId, string targetFolderId)
    {
        if (!_project.TryMoveAssetFolder(folderId, targetFolderId)) return;
        _libraryVaultPanel.SelectAssetFolder(folderId);
    }

    private void MoveDrawingObjectToAssetFolder(string drawingObjectId, string targetFolderId)
    {
        _project.TryMoveDrawingObjectToAssetFolder(drawingObjectId, targetFolderId);
    }

    private void DeleteDrawingObject(string drawingObjectId)
    {
        if (!CommitTextEdit()) return;
        var index = -1;
        for (var i = 0; i < _drawingObjects.Count; i++)
        {
            if (!string.Equals(_drawingObjects[i].Id, drawingObjectId, StringComparison.Ordinal)) continue;
            index = i;
            break;
        }

        if (index < 0) return;
        if (_drawingObjects.Count(item => item.IsLibrarySymbol) <= 1)
        {
            ModernMessageDialog.Show(
                this,
                UiLocalization.T("A project must retain at least one symbol."),
                UiLocalization.T("Delete Symbol"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        var drawingObject = _drawingObjects[index];
        var sceneInstanceCount = _scenes.Sum(scene => scene.Instances.Count(instance => string.Equals(instance.DrawingObjectId, drawingObjectId, StringComparison.Ordinal)));
        var nestedInstanceCount = _drawingObjects.Sum(container => container.Instances.Count(instance => string.Equals(instance.DrawingObjectId, drawingObjectId, StringComparison.Ordinal)));
        var referenceNotice = sceneInstanceCount + nestedInstanceCount > 0
            ? UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
                ? $"\r\n\r\n同时会移除引用它的 {sceneInstanceCount} 个场景实例和 {nestedInstanceCount} 个嵌套实例。"
                : $"\r\n\r\nThis will also remove {sceneInstanceCount} scene instance(s) and {nestedInstanceCount} nested instance(s) that reference it."
            : string.Empty;
        var deletePrompt = UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
            ? $"删除元件“{drawingObject.Name}”？{referenceNotice}"
            : $"Delete symbol \"{drawingObject.Name}\"?{referenceNotice}";
        if (ModernMessageDialog.Show(
                this,
                deletePrompt,
                UiLocalization.T("Delete Symbol"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        CommitDrawingObjectDeletion(drawingObjectId);
    }

    private bool CommitDrawingObjectDeletion(string drawingObjectId)
    {
        if (IsSymbolEditing && !ExitSceneSymbolEditing()) return false;
        var index = Array.FindIndex(_drawingObjects.ToArray(), item => item.Id == drawingObjectId);
        if (index < 0) return false;
        var drawingObject = _drawingObjects[index];
        var wasSceneBuildingContext = IsSceneBuildingContext();
        var deletionHistory = CaptureSymbolDeletionHistory(drawingObject, index);
        if (!_project.TryRemoveDrawingObject(drawingObjectId, out _)) return false;

        if (_activeDrawingObjectIndex > index) _activeDrawingObjectIndex--;
        else if (_activeDrawingObjectIndex == index) _activeDrawingObjectIndex = Math.Min(index, _drawingObjects.Count - 1);

        PushSymbolDeletionHistory(deletionHistory);
        if (wasSceneBuildingContext) BindSceneEditStageCore(resetView: false, preserveHistory: true);
        else BindActiveDrawingObjectSceneCore(resetView: false, preserveHistory: true);
        BuildDrawingObjectTabs();
        AppLog.Info($"Deleted symbol: {drawingObject.Name}");
        return true;
    }

    private void RefreshDrawingObjectAssetPresentation()
    {
        BuildDrawingObjectTabs();
        _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
        _libraryVaultPanel.RefreshProjectObjects();
        if (IsSceneBuildingContext()) RebuildSceneComposition();
        else RebuildDrawingObjectUnderlay();
        UpdateInspector();
        UpdateStatusBar();
        _stage.Invalidate();
    }

    private DrawingObjectDefinition? ActiveDrawingObject()
    {
        return _activeDrawingObjectIndex >= 0 && _activeDrawingObjectIndex < _drawingObjects.Count
            ? _drawingObjects[_activeDrawingObjectIndex]
            : null;
    }

    private void BindActiveDrawingObjectScene(bool resetView) => BindActiveDrawingObjectSceneCore(resetView, false);

    private void BindActiveDrawingObjectSceneCore(bool resetView, bool preserveHistory, bool refreshPanels = true)
    {
        if (_inspectorGeometryGesture) CompleteInspectorGeometryEdit();
        if (_anchorGesture) CompleteAnchorEdit();
        CompleteFillEdgeBezierSessionForContextChange();
        CancelTraditionalPenPath();
        CancelPenCurve();
        var drawingObject = ActiveDrawingObject();
        if (drawingObject is null)
        {
            if (_drawingObjects.Count == 0)
            {
                _project.AddDrawingObject("Symbol 001");
            }

            _activeDrawingObjectIndex = 0;
            drawingObject = _drawingObjects[0];
        }

        var nextScene = drawingObject.Scene;
        if (_symbolEditingSession is { } session
            && (session.SymbolId != drawingObject.Id || ActiveScene()?.Id != session.SceneId))
            ClearSymbolEditingSession();
        if (!preserveHistory && !ReferenceEquals(_scene, nextScene)) ResetUndoHistory();
        _scene = nextScene;
        if (_scene.LayerCount <= 0) _scene.CreateEmpty();
        _stage.BindScene(_scene, editingSymbol: drawingObject.IsLibrarySymbol, enteringSymbol: IsSymbolEditing);
        _stage.ConfigureReferenceView(null);
        ApplySymbolEditingReference();
        _timeline.BindContext(drawingObject);
        _libraryVaultPanel.BindScene(_scene, () => _selectedObject);
        _libraryVaultPanel.SetActiveDrawingObject(drawingObject.Id);
        ApplyProjectPlaybackSettingsToCurrentContext();
        SyncTimelineFrameRange();
        SetFrame(Math.Clamp(_frame, 0, _scene.FrameCount - 1));
        ClearSelection();
        if (refreshPanels) RefreshLayers();
        else _timeline.RefreshTimeline();
        if (resetView) _stage.ResetDefaultView();
        if (!refreshPanels) return;
        UpdateInspector();
        UpdateStatusBar();
    }

    private void BindSceneEditStage(bool resetView) => BindSceneEditStageCore(resetView, false);

    private void BindSceneEditStageCore(bool resetView, bool preserveHistory, bool preserveTimelineBinding = false,
        bool refreshPanels = true)
    {
        CloseNativeExtensionChunk(restoreTimeline: false);
        if (_inspectorGeometryGesture) CompleteInspectorGeometryEdit();
        if (_anchorGesture) CompleteAnchorEdit();
        if (IsSymbolEditing) ClearSymbolEditingSession();
        CompleteFillEdgeBezierSessionForContextChange();
        CancelTraditionalPenPath();
        CancelPenCurve();
        var sceneDefinition = ActiveScene();
        var nextScene = sceneDefinition?.ActiveMaskScene()
            ?? (ShouldUseSceneDrawingSurface(sceneDefinition) ? sceneDefinition!.DrawingScene : _sceneEditStage);
        if (!preserveHistory && !ReferenceEquals(_scene, nextScene))
        {
            if (ReferenceEquals(_timeline.Context, sceneDefinition)) ResetCanvasUndoHistory();
            else ResetUndoHistory();
        }
        _scene = nextScene;
        if (_scene.LayerCount <= 0) _scene.CreateEmpty();
        _stage.BindScene(_scene);
        _stage.ConfigureReferenceView(
            sceneDefinition,
            sceneDefinition?.ActiveMaskScene() is not null
                ? SceneDimension.TwoD
                : ActiveSceneViewDimension());
        if (sceneDefinition is not null)
        {
            if (!preserveTimelineBinding || !ReferenceEquals(_timeline.Context, sceneDefinition))
                _timeline.BindSceneDefinition(sceneDefinition);
        }
        else _timeline.BindScene(_scene);
        _libraryVaultPanel.BindScene(_scene, () => _selectedObject);
        _libraryVaultPanel.SetActiveDrawingObject(ActiveDrawingObject()?.Id);
        ApplyProjectPlaybackSettingsToCurrentContext();
        SyncTimelineFrameRange();
        SetFrame(
            _frame,
            refreshScenePanels: false,
            reuseCachedSceneComposition: true);
        ClearSelection();
        if (refreshPanels) RefreshLayers();
        else _timeline.RefreshTimeline();
        if (!_lastSceneCompositionReused || _playing || IsSceneDrawingContext())
        {
            _hierarchyPanel.BindScene(_scene);
        }
        _sceneEditorPanel.BindProject(_scenes, _activeSceneIndex, _drawingObjects);
        if (resetView) _stage.ResetDefaultView();
        if (!refreshPanels) return;
        UpdateInspector();
        UpdateStatusBar();
    }

    private void RebuildSceneComposition(
        bool refreshScenePanels = true,
        bool reuseCachedComposition = false)
    {
        RebuildSceneCompositionCore(
            refreshScenePanels,
            reuseCachedComposition,
            preserveWorkspaceFrameCache: false);
    }

    private void RebuildSceneCompositionPreservingWorkspaceFrameCache(
        bool refreshScenePanels = true,
        bool reuseCachedComposition = false)
    {
        RebuildSceneCompositionCore(
            refreshScenePanels,
            reuseCachedComposition,
            preserveWorkspaceFrameCache: true);
    }

    private void RebuildSceneCompositionCore(
        bool refreshScenePanels,
        bool reuseCachedComposition,
        bool preserveWorkspaceFrameCache,
        SceneTranslation? translation = null)
    {
        using var navigationTrace = NavigationTrace.Measure();
        if (!IsSceneBuildingContext()) return;
        _stage.HeldBlockScrubFrame = null;
        RestoreEditableCompositionScene();
        var sceneDefinition = ActiveScene();
        var frameCompositionCached = PrepareSceneFrameCompositionCache(sceneDefinition, preserveWorkspaceFrameCache,
            rebindWorkspace: _switchingWorkspace && reuseCachedComposition);
        var editable = sceneDefinition?.ActiveMaskScene()
            ?? (ShouldUseSceneDrawingSurface(sceneDefinition) ? sceneDefinition!.DrawingScene : _sceneEditStage);
        if (!ReferenceEquals(_scene, editable))
        {
            ClearSelection();
            if (sceneDefinition is not null && IsSceneWorkspaceSelected &&
                ((ReferenceEquals(_scene, sceneDefinition.DrawingScene) && ReferenceEquals(editable, _sceneEditStage)) ||
                 (ReferenceEquals(_scene, _sceneEditStage) && ReferenceEquals(editable, sceneDefinition.DrawingScene))))
                _stage.TransferFrontView(toComposition: ReferenceEquals(editable, _sceneEditStage));
            _scene = editable;
            _stage.BindScene(editable);
            _libraryVaultPanel.BindScene(editable, () => _selectedObject);
            InvalidateSceneCompositionCache();
        }
        _scene.EditFrame = _frame;
        _lastSceneCompositionReused = frameCompositionCached
            || reuseCachedComposition && _sceneCompositionCacheFrame == _frame
                && SceneCompositionSourcesMatch(sceneDefinition);
        if (!_lastSceneCompositionReused)
        {
            using var buildTrace = NavigationTrace.Measure("BuildSceneFrame");
            var destination = _sceneEditStage;
            if (sceneDefinition is { BlockGrid: null } && IsSceneDrawingContext())
                destination.CompositionCurves = _editorCurves;
            try
            {
                var translated = translation is null ? null : TryRecomposeTranslation(sceneDefinition, translation);
                _sceneCompositionResult = translated ?? SceneCompositionBuilder.Build(
                    destination,
                    sceneDefinition,
                    _drawingObjects,
                    _frame,
                    _playbackSettings.Fps,
                    includeDirectDrawing: !IsSceneDrawingContext(),
                    compositeWithHostLayers: IsSceneDrawingContext());
            }
            finally { destination.CompositionCurves = null; }
            // Build materializes all derived geometry at local frame zero.
            // Restore the editor's frame just as on a cached scene binding.
            if (ReferenceEquals(_scene, destination)) destination.EditFrame = _frame;
            CaptureSceneCompositionCache(sceneDefinition);
            StoreSceneFrameCompositionCache(sceneDefinition);
        }
        var cachedSeek = _syncingFrame && frameCompositionCached && preserveWorkspaceFrameCache
            && IsSceneDrawingContext() && _stage.Frame != _frame;
        var active = _sceneFrameCompositions.Count > 0 ? _sceneFrameCompositions[^1] : null;
        _stage.SetSceneCompositionResult(
            _sceneCompositionResult,
            _sceneEditStage,
            preserveWorkspaceFrameCache: _playing || preserveWorkspaceFrameCache,
            requestPaint: !cachedSeek,
            projectedFrame: !_playing && active is not null && active.Frame == _frame
                && ReferenceEquals(active.Scene, _scene) && ReferenceEquals(active.Composition, _sceneCompositionResult)
                ? (active.ImageKey, _frame) : default);
        var clips = BuildSceneCompositionMaskClips(sceneDefinition);
        if (!cachedSeek || clips.Count != 0 || _stage.SceneCompositionMaskClips.Count != 0)
            _stage.SetSceneCompositionMaskClips(clips, preserveWorkspaceFrameCache: _playing || preserveWorkspaceFrameCache);
        if (IsSceneDrawingContext())
        {
            BindSceneDrawingUnderlay(requestPaint: !cachedSeek);
        }
        else if (IsSceneMaskEditing())
        {
            _stage.BindUnderlayScene(_sceneEditStage);
        }
        else
        {
            _stage.BindUnderlayScene(null);
        }
        _sceneInstancePreviewDirty = false;
        RefreshSelectedSceneInstanceObjectIndices();
        RebuildOnionSkinPreview();
        if (!_playing && refreshScenePanels)
        {
            using var hierarchyTrace = NavigationTrace.Measure("BindSceneHierarchy");
            _hierarchyPanel.BindScene(_scene);
        }

        UpdateSceneInstanceSelectionOverlay();
        UpdateTransformOverlay();
        RefreshStageLayerContentHighlight();
        // The new binding and Stage.Frame already request presentation on a seek.
        if (cachedSeek) return;
        if (preserveWorkspaceFrameCache) _stage.InvalidatePreservingWorkspaceFrameCache();
        else _stage.Invalidate();
    }

    private bool SceneCompositionSourcesMatch(SceneDefinition? sceneDefinition, bool allowDrawingUnderlay = false)
    {
        if (!allowDrawingUnderlay && IsSceneDrawingContext()) return false;
        if (!SceneCompositionHostMatches(sceneDefinition)) return false;
        var symbols = _drawingObjects;
        for (var index = 0; index < symbols.Count; index++)
        {
            var source = symbols[index].Scene;
            ref readonly var cached = ref _sceneCompositionSourceRevisions[index];
            if (!ReferenceEquals(cached.Scene, source)
                || cached.GeometryRevision != source.GeometryRevision
                || cached.SummaryRevision != source.SummaryRevision)
                return false;
        }
        return true;
    }

    private bool SceneCompositionHostMatches(SceneDefinition? sceneDefinition)
    {
        if (!_sceneCompositionCacheValid
            || _sceneInstancePreviewDirty
            || !ReferenceEquals(_sceneCompositionCacheScene, sceneDefinition)
            || _sceneCompositionCacheFps != _playbackSettings.Fps
            || _sceneCompositionDirectRevisions != SceneCompositionDirectRevisions(sceneDefinition)
            || _sceneCompositionSourceRevisions.Length != _drawingObjects.Count)
        {
            return false;
        }

        var maskIndex = 0;
        if (sceneDefinition is not null)
        {
            foreach (var layer in sceneDefinition.Layers)
            {
                if (layer.MaskScene is not { } mask) continue;
                if (maskIndex >= _sceneCompositionMaskRevisions.Length
                    || _sceneCompositionMaskRevisions[maskIndex++] != SceneCompositionMaskRevision(mask)) return false;
            }
        }

        return maskIndex == _sceneCompositionMaskRevisions.Length;
    }

    private void CaptureSceneCompositionCache(SceneDefinition? sceneDefinition)
    {
        var revisions = new (VectorScene Scene, long GeometryRevision, long SummaryRevision)[_drawingObjects.Count];
        for (var index = 0; index < _drawingObjects.Count; index++)
        {
            var source = _drawingObjects[index].Scene;
            revisions[index] = (source, source.GeometryRevision, source.SummaryRevision);
        }

        _sceneCompositionCacheScene = sceneDefinition;
        _sceneCompositionCacheFrame = _frame;
        _sceneCompositionCacheFps = _playbackSettings.Fps;
        _sceneCompositionDirectRevisions = SceneCompositionDirectRevisions(sceneDefinition);
        _sceneCompositionMaskRevisions = sceneDefinition?.Layers.Select(layer => layer.MaskScene).OfType<VectorScene>()
            .Select(SceneCompositionMaskRevision).ToArray() ?? [];
        _sceneCompositionSourceRevisions = revisions;
        _sceneCompositionCacheValid = true;
    }

    private static (long Geometry, long Summary, long ActiveContent, long Presentation)
        SceneCompositionDirectRevisions(SceneDefinition? definition) => definition?.DrawingScene is { } drawing
            ? (drawing.GeometryRevision, drawing.SummaryRevision, drawing.ActiveContentRevision, drawing.LayerPresentationRevision)
            : default;

    private static (VectorScene Scene, long Geometry, long Summary, long ActiveContent, long Presentation)
        SceneCompositionMaskRevision(VectorScene mask) =>
            (mask, mask.GeometryRevision, mask.SummaryRevision, mask.ActiveContentRevision, mask.LayerPresentationRevision);

    private void InvalidateSceneCompositionCache()
    {
        InvalidateCachedSceneFrames();
        _sceneCompositionCacheValid = false;
        _sceneCompositionCacheScene = null;
        _sceneCompositionSourceRevisions = [];
        _sceneCompositionMaskRevisions = [];
    }

    private void InvalidateCachedSceneFrames()
    {
        ClearPreparedWorkspaceFrames();
        ClearSceneFrameCompositions();
        _lastSceneCompositionReused = false;
    }

    private void RebuildEditableInstanceComposition()
    {
        if (IsSceneCompositionContext()) RebuildSceneComposition();
        else RebuildDrawingObjectUnderlay();
    }

    private void RebuildDrawingObjectUnderlay()
    {
        if (IsSceneBuildingContext())
        {
            if (IsSceneMaskEditing() || IsSceneDrawingContext())
            {
                SynchronizeActiveSceneMaskTimelineContent();
                RebuildSceneComposition();
                return;
            }
            _drawingObjectUnderlayResult = SceneCompositionResult.Empty;
            _stage.BindUnderlayScene(null);
            RebuildOnionSkinPreview();
            return;
        }

        _drawingObjectUnderlayResult = SceneCompositionBuilder.BuildDrawingObjectChildren(
            _drawingObjectUnderlayStage,
            ActiveDrawingObject(),
            _drawingObjects,
            _frame,
            _playbackSettings.Fps,
            compositeWithHostLayers: true);
        _sceneInstancePreviewDirty = false;
        RefreshSelectedSceneInstanceObjectIndices();
        _stage.BindUnderlayComposition(_drawingObjectUnderlayStage, _drawingObjectUnderlayResult);
        RebuildOnionSkinPreview();
        UpdateSceneInstanceSelectionOverlay();
        UpdateTransformOverlay();
        RefreshStageLayerContentHighlight();
    }

    private void RebuildOnionSkinPreview()
    {
        RebuildOnionSkinPreviewCore();
        // The track samples the same pointer range the onion skin just resolved, so it is rebuilt
        // after every onion-skin refresh, including the paths that clear the preview.
        RebuildMotionTrackPreview();
    }

    private void RebuildOnionSkinPreviewCore()
    {
        if (_playing)
        {
            if (_stage.OnionSkinScene is not null) _stage.BindOnionSkinScene(null);
            return;
        }

        if (IsSceneBuildingContext())
        {
            RebuildSceneOnionSkinPreview();
            return;
        }

        if (!_scene.HasOnionSkinPreviewEnabled)
        {
            if (_stage.OnionSkinScene is not null) _stage.BindOnionSkinScene(null);
            return;
        }

        var masks = SceneCompositionBuilder.BuildDrawingObjectOnionSkin(
            _onionSkinStage,
            ActiveDrawingObject(),
            _drawingObjects,
            _frame,
            _playbackSettings.Fps,
            includeLocalArtwork: true);
        _stage.BindOnionSkinComposition(_onionSkinStage, masks);
    }

    /// <summary>
    /// Scene Building onion skin: composes each requested neighbouring frame of
    /// the scene definition and tints it, matching the drawing-mode preview.
    /// </summary>
    private void RebuildSceneOnionSkinPreview()
    {
        var sceneDefinition = ActiveScene();
        if (sceneDefinition is null || !sceneDefinition.HasOnionSkinPreviewEnabled)
        {
            if (_stage.OnionSkinScene is not null) _stage.BindOnionSkinScene(null);
            return;
        }

        var masks = SceneCompositionBuilder.BuildSceneOnionSkin(
            _sceneOnionSkinStage,
            sceneDefinition,
            _drawingObjects,
            _frame,
            _playbackSettings.Fps);
        _stage.BindOnionSkinComposition(_sceneOnionSkinStage, masks);
    }

    private void SelectDrawingObject(int index)
    {
        if (index < 0 || index >= _drawingObjects.Count) return;
        if (!CommitTextEdit()) return;
        if (IsSymbolEditing)
        {
            OpenDrawingObjectEditor(_drawingObjects[index].Id);
            return;
        }
        if (!_drawingObjects[index].IsOpenCanvas)
            _currentScopeDrawingObjectId = _drawingObjects[index].Id;
        _activeDrawingObjectIndex = index;
        if (IsSceneWorkspaceSelected) BindSceneEditStageCore(resetView: false, preserveHistory: true);
        else BindActiveDrawingObjectScene(resetView: true);
        BuildDrawingObjectTabs();
        RefreshToolButtons();
        AppLog.Info($"Selected symbol tab: {_drawingObjects[index].Name}");
    }

    private bool OpenDrawingObjectEditor(string drawingObjectId)
    {
        if (!CommitTextEdit()) return false;
        if (IsSymbolEditing) ClearSymbolEditingSession();
        var index = -1;
        for (var i = 0; i < _drawingObjects.Count; i++)
        {
            if (!string.Equals(_drawingObjects[i].Id, drawingObjectId, StringComparison.Ordinal)) continue;
            index = i;
            break;
        }

        if (index < 0) return false;
        if (!_drawingObjects[index].IsOpenCanvas)
            _currentScopeDrawingObjectId = _drawingObjects[index].Id;

        StopPlayback();
        FinishPointerInteractionForFrameChange();
        _activeDrawingObjectIndex = index;
        BuildDrawingObjectTabs();
        if (_workspaceTabs.SelectedView == WorkspaceView.BasicDrawing)
        {
            BindActiveDrawingObjectScene(resetView: false);
        }
        else
        {
            _workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
        }

        AppLog.Info($"Opened symbol editor: {_drawingObjects[index].Name}");
        return true;
    }

    private void AddTool(FlowLayoutPanel panel, SvgIconKind icon, ToolMode tool, string displayName)
    {
        var button = new SvgIconButton(icon) { Margin = new Padding(0, 0, 0, 4), Tag = tool, AccessibleName = displayName };
        Theme.StyleButton(button);
        button.MouseEnter += (_, _) =>
        {
            HideToolFlyouts();
            _toolTip.ShowFor(button, displayName);
        };
        button.MouseLeave += (_, _) => _toolTip.HideTip();
        button.Click += (_, _) => ActivateTool(tool);
        _toolButtons[tool] = button;
        panel.Controls.Add(button);
    }

    private static SvgIconButton CreateToolFlyoutButton(ToolMode tool, string displayName, bool isLast)
    {
        return new SvgIconButton(ToolIconKind(tool))
        {
            Width = Theme.ToolFlyoutButtonWidth,
            Margin = new Padding(0, 0, 0, isLast ? 0 : Theme.GapXs),
            Tag = tool,
            Text = UiLocalization.T(displayName),
            TextAlign = ContentAlignment.MiddleLeft,
            AccessibleName = displayName
        };
    }

    private void AddToolPairGroup(FlowLayoutPanel panel, Control overlayParent, ToolPairGroup group)
    {
        var parent = new SvgIconButton(ToolIconKind(group.ActiveTool))
        {
            Margin = new Padding(0, 0, 0, 4),
            Tag = group.ActiveTool,
            AccessibleName = ToolPairName(group.ActiveTool),
            ShowsToolGroupIndicator = true
        };
        group.ParentButton = parent;
        Theme.StyleButton(parent);
        BindToolGroupFlyoutTrigger(parent, () => ShowToolPairFlyout(group));
        parent.MouseLeave += (_, _) => ScheduleToolPairFlyoutHideAfter(group, 350);
        parent.Click += (_, _) =>
        {
            ActivateTool(group.ActiveTool);
            ShowToolPairFlyout(group);
        };
        panel.Controls.Add(parent);

        var flyout = new FlowLayoutPanel
        {
            Width = Theme.ToolFlyoutPanelWidth,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(4),
            Visible = false
        };
        group.Flyout = flyout;
        PaintRoundedFlyoutBorder(flyout);
        flyout.MouseEnter += (_, _) => ShowToolPairFlyout(group);
        flyout.MouseLeave += (_, _) => ScheduleToolPairFlyoutHideAfter(group, 350);
        overlayParent.Controls.Add(flyout);

        foreach (var tool in group.Tools)
        {
            var displayName = ToolPairName(tool);
            var button = CreateToolFlyoutButton(tool, displayName, tool == group.Tools[^1]);
            Theme.StyleButton(button);
            button.MouseEnter += (_, _) =>
            {
                _toolTip.ShowFor(button, displayName);
                ShowToolPairFlyout(group);
            };
            button.MouseLeave += (_, _) =>
            {
                _toolTip.HideTip();
                ScheduleToolPairFlyoutHideAfter(group, 350);
            };
            button.Click += (_, _) =>
            {
                ActivateTool(tool);
                HideToolPairFlyout(group);
            };
            group.FlyoutButtons[tool] = button;
            flyout.Controls.Add(button);
        }
    }

    private void ShowToolPairFlyout(ToolPairGroup group)
    {
        if (group.ParentButton is null || group.Flyout is null || group.ParentButton.Parent is not Control tools) return;
        if (!group.Tools.Any(IsToolVisibleForCurrentContext))
        {
            HideToolPairFlyout(group);
            return;
        }
        HideShapeToolFlyout();
        HideLineToolFlyout();
        HideBrushToolFlyout();
        if (!ReferenceEquals(group, _selectionToolGroup)) HideToolPairFlyout(_selectionToolGroup);
        if (!ReferenceEquals(group, _lassoToolGroup)) HideToolPairFlyout(_lassoToolGroup);
        if (!ReferenceEquals(group, _transformToolGroup)) HideToolPairFlyout(_transformToolGroup);
        if (!ReferenceEquals(group, _paintToolGroup)) HideToolPairFlyout(_paintToolGroup);
        group.HideAtUtc = default;
        if (group.Flyout.Visible)
        {
            StartToolPairFlyoutVisibilityCheck(group);
            return;
        }
        tools.PerformLayout();
        LayoutToolFlyout(group.Flyout, group.ParentButton);
        group.Flyout.Visible = true;
        group.Flyout.BringToFront();
        StartToolPairFlyoutVisibilityCheck(group);
        RefreshToolButtons();
    }

    private void HideToolPairFlyout(ToolPairGroup? group)
    {
        if (group is null) return;
        group.HideTimer.Stop();
        group.HideAtUtc = default;
        if (group.Flyout is not null) group.Flyout.Visible = false;
    }

    private void ScheduleToolPairFlyoutHideAfter(ToolPairGroup group, int delayMilliseconds)
    {
        if (group.Flyout is null) return;
        group.HideAtUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(1, delayMilliseconds));
        StartToolPairFlyoutVisibilityCheck(group);
    }

    private void StartToolPairFlyoutVisibilityCheck(ToolPairGroup group)
    {
        if (group.Flyout is null || !group.Flyout.Visible) return;
        if (!group.HideTimer.Enabled) group.HideTimer.Start();
    }

    private void UpdateToolPairFlyoutVisibility(ToolPairGroup group)
    {
        if (group.ParentButton is null || group.Flyout is null || !group.Flyout.Visible)
        {
            group.HideTimer.Stop();
            return;
        }

        if (group.HideAtUtc != default && DateTime.UtcNow >= group.HideAtUtc)
        {
            HideToolPairFlyout(group);
            return;
        }

        if (group.HideAtUtc != default) return;
        var keepOpen = Rectangle.Union(
            group.ParentButton.RectangleToScreen(group.ParentButton.ClientRectangle),
            group.Flyout.RectangleToScreen(group.Flyout.ClientRectangle));
        keepOpen.Inflate(8, 8);
        if (!keepOpen.Contains(Cursor.Position)) HideToolPairFlyout(group);
    }

    private void AddShapeToolGroup(FlowLayoutPanel panel, Control overlayParent)
    {
        _shapeToolButton = new SvgIconButton(ToolIconKind(_activeShapeTool))
        {
            Margin = new Padding(0, 0, 0, 4),
            Tag = _activeShapeTool,
            AccessibleName = ShapeToolName(_activeShapeTool),
            ShowsToolGroupIndicator = true
        };
        Theme.StyleButton(_shapeToolButton);
        BindToolGroupFlyoutTrigger(_shapeToolButton, ShowShapeToolFlyout);
        _shapeToolButton.MouseLeave += (_, _) =>
        {
            StartShapeFlyoutVisibilityCheck();
        };
        _shapeToolButton.Click += (_, _) =>
        {
            ActivateTool(_activeShapeTool);
            ShowShapeToolFlyout();
        };
        panel.Controls.Add(_shapeToolButton);

        _shapeToolFlyout = new FlowLayoutPanel
        {
            Width = Theme.ToolFlyoutPanelWidth,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(4),
            Visible = false
        };
        PaintRoundedFlyoutBorder(_shapeToolFlyout);
        _shapeToolFlyout.MouseEnter += (_, _) => ShowShapeToolFlyout();
        _shapeToolFlyout.MouseLeave += (_, _) => StartShapeFlyoutVisibilityCheck();
        overlayParent.Controls.Add(_shapeToolFlyout);

        foreach (var tool in _shapeTools)
        {
            var displayName = ShapeToolName(tool);
            var button = CreateToolFlyoutButton(tool, displayName, tool == _shapeTools[^1]);
            Theme.StyleButton(button);
            button.MouseEnter += (_, _) =>
            {
                _toolTip.ShowFor(button, displayName);
                ShowShapeToolFlyout();
            };
            button.MouseLeave += (_, _) =>
            {
                _toolTip.HideTip();
                StartShapeFlyoutVisibilityCheck();
            };
            button.Click += (_, _) =>
            {
                ActivateTool(tool);
                HideShapeToolFlyout();
            };
            _shapeFlyoutButtons[tool] = button;
            _shapeToolFlyout.Controls.Add(button);
        }
    }

    private void ShowShapeToolFlyout()
    {
        if (_shapeToolButton is null || _shapeToolFlyout is null || _shapeToolButton.Parent is not Control tools) return;
        if (!_shapeTools.Any(IsToolVisibleForCurrentContext))
        {
            HideShapeToolFlyout();
            return;
        }
        HideLineToolFlyout();
        HideBrushToolFlyout();
        HideToolPairFlyout(_selectionToolGroup);
        HideToolPairFlyout(_lassoToolGroup);
        HideToolPairFlyout(_transformToolGroup);
        HideToolPairFlyout(_paintToolGroup);
        _shapeFlyoutHideAtUtc = default;
        if (_shapeToolFlyout.Visible)
        {
            StartShapeFlyoutVisibilityCheck();
            return;
        }
        tools.PerformLayout();
        LayoutToolFlyout(_shapeToolFlyout, _shapeToolButton);
        _shapeToolFlyout.Visible = true;
        _shapeToolFlyout.BringToFront();
        StartShapeFlyoutVisibilityCheck();
        RefreshToolButtons();
    }

    private void HideShapeToolFlyout()
    {
        _shapeFlyoutHideTimer.Stop();
        _shapeFlyoutHideAtUtc = default;
        if (_shapeToolFlyout is null) return;
        _shapeToolFlyout.Visible = false;
    }

    private void HideToolFlyouts()
    {
        HideShapeToolFlyout();
        HideLineToolFlyout();
        HideBrushToolFlyout();
        HideToolPairFlyout(_selectionToolGroup);
        HideToolPairFlyout(_lassoToolGroup);
        HideToolPairFlyout(_transformToolGroup);
        HideToolPairFlyout(_paintToolGroup);
    }

    private void ScheduleShapeToolFlyoutHideAfter(int delayMilliseconds)
    {
        if (_shapeToolFlyout is null) return;
        _shapeFlyoutHideAtUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(1, delayMilliseconds));
        StartShapeFlyoutVisibilityCheck();
    }

    private void StartShapeFlyoutVisibilityCheck()
    {
        if (_shapeToolFlyout is null || !_shapeToolFlyout.Visible) return;
        if (!_shapeFlyoutHideTimer.Enabled) _shapeFlyoutHideTimer.Start();
    }

    private void UpdateShapeToolFlyoutVisibility()
    {
        if (_shapeToolButton is null || _shapeToolFlyout is null || !_shapeToolFlyout.Visible)
        {
            _shapeFlyoutHideTimer.Stop();
            return;
        }

        if (_shapeFlyoutHideAtUtc != default && DateTime.UtcNow >= _shapeFlyoutHideAtUtc)
        {
            HideShapeToolFlyout();
            return;
        }

        if (_shapeFlyoutHideAtUtc != default) return;
        if (!IsPointerInsideShapeToolFlyout()) HideShapeToolFlyout();
    }

    private bool IsPointerInsideShapeToolFlyout()
    {
        if (_shapeToolButton is null || _shapeToolFlyout is null) return false;
        var keepOpen = Rectangle.Union(
            _shapeToolButton.RectangleToScreen(_shapeToolButton.ClientRectangle),
            _shapeToolFlyout.RectangleToScreen(_shapeToolFlyout.ClientRectangle));
        keepOpen.Inflate(8, 8);
        return keepOpen.Contains(Cursor.Position);
    }

    private void AddLineToolGroup(FlowLayoutPanel panel, Control overlayParent)
    {
        _lineToolButton = new SvgIconButton(ToolIconKind(_activeLineTool))
        {
            Margin = new Padding(0, 0, 0, 4),
            Tag = _activeLineTool,
            AccessibleName = LineToolName(_activeLineTool),
            ShowsToolGroupIndicator = true
        };
        Theme.StyleButton(_lineToolButton);
        BindToolGroupFlyoutTrigger(_lineToolButton, ShowLineToolFlyout);
        _lineToolButton.MouseLeave += (_, _) => ScheduleLineToolFlyoutHideAfter(350);
        _lineToolButton.Click += (_, _) =>
        {
            ActivateTool(_activeLineTool);
            ShowLineToolFlyout();
        };
        panel.Controls.Add(_lineToolButton);

        _lineToolFlyout = new FlowLayoutPanel
        {
            Width = Theme.ToolFlyoutPanelWidth,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(4),
            Visible = false
        };
        PaintRoundedFlyoutBorder(_lineToolFlyout);
        _lineToolFlyout.MouseEnter += (_, _) => ShowLineToolFlyout();
        _lineToolFlyout.MouseLeave += (_, _) => ScheduleLineToolFlyoutHideAfter(350);
        overlayParent.Controls.Add(_lineToolFlyout);

        foreach (var tool in _lineTools)
        {
            var displayName = LineToolName(tool);
            var button = CreateToolFlyoutButton(tool, displayName, tool == _lineTools[^1]);
            Theme.StyleButton(button);
            button.MouseEnter += (_, _) =>
            {
                _toolTip.ShowFor(button, displayName);
                ShowLineToolFlyout();
            };
            button.MouseLeave += (_, _) =>
            {
                _toolTip.HideTip();
                ScheduleLineToolFlyoutHideAfter(350);
            };
            button.Click += (_, _) =>
            {
                ActivateTool(tool);
                HideLineToolFlyout();
            };
            _lineFlyoutButtons[tool] = button;
            _lineToolFlyout.Controls.Add(button);
        }
    }

    private void AddBrushToolGroup(FlowLayoutPanel panel, Control overlayParent)
    {
        _brushToolButton = new SvgIconButton(ToolIconKind(_activeBrushTool))
        {
            Margin = new Padding(0, 0, 0, 4),
            Tag = _activeBrushTool,
            AccessibleName = BrushToolName(_activeBrushTool),
            ShowsToolGroupIndicator = true
        };
        Theme.StyleButton(_brushToolButton);
        BindToolGroupFlyoutTrigger(_brushToolButton, ShowBrushToolFlyout);
        _brushToolButton.MouseLeave += (_, _) => ScheduleBrushToolFlyoutHideAfter(350);
        _brushToolButton.Click += (_, _) =>
        {
            ActivateTool(_activeBrushTool);
            ShowBrushToolFlyout();
        };
        panel.Controls.Add(_brushToolButton);

        _brushToolFlyout = new FlowLayoutPanel
        {
            Width = Theme.ToolFlyoutPanelWidth,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(4),
            Visible = false
        };
        PaintRoundedFlyoutBorder(_brushToolFlyout);
        _brushToolFlyout.MouseEnter += (_, _) => ShowBrushToolFlyout();
        _brushToolFlyout.MouseLeave += (_, _) => ScheduleBrushToolFlyoutHideAfter(350);
        overlayParent.Controls.Add(_brushToolFlyout);

        foreach (var tool in _brushTools)
        {
            var displayName = BrushToolName(tool);
            var button = CreateToolFlyoutButton(tool, displayName, tool == _brushTools[^1]);
            Theme.StyleButton(button);
            button.MouseEnter += (_, _) =>
            {
                _toolTip.ShowFor(button, displayName);
                ShowBrushToolFlyout();
            };
            button.MouseLeave += (_, _) =>
            {
                _toolTip.HideTip();
                ScheduleBrushToolFlyoutHideAfter(350);
            };
            button.Click += (_, _) =>
            {
                ActivateTool(tool);
                HideBrushToolFlyout();
            };
            _brushFlyoutButtons[tool] = button;
            _brushToolFlyout.Controls.Add(button);
        }
    }

    private void ShowBrushToolFlyout()
    {
        if (_brushToolButton is null || _brushToolFlyout is null || _brushToolButton.Parent is not Control tools) return;
        if (!_brushTools.Any(IsToolVisibleForCurrentContext))
        {
            HideBrushToolFlyout();
            return;
        }
        HideShapeToolFlyout();
        HideLineToolFlyout();
        HideToolPairFlyout(_selectionToolGroup);
        HideToolPairFlyout(_lassoToolGroup);
        HideToolPairFlyout(_transformToolGroup);
        HideToolPairFlyout(_paintToolGroup);
        _brushFlyoutHideAtUtc = default;
        _brushFlyoutHideTimer.Stop();
        if (_brushToolFlyout.Visible) return;
        tools.PerformLayout();
        LayoutToolFlyout(_brushToolFlyout, _brushToolButton);
        _brushToolFlyout.Visible = true;
        _brushToolFlyout.BringToFront();
        RefreshToolButtons();
    }

    private void HideBrushToolFlyout()
    {
        _brushFlyoutHideTimer.Stop();
        _brushFlyoutHideAtUtc = default;
        if (_brushToolFlyout is not null) _brushToolFlyout.Visible = false;
    }

    private void ScheduleBrushToolFlyoutHideAfter(int delayMilliseconds)
    {
        if (_brushToolFlyout is null) return;
        _brushFlyoutHideAtUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(1, delayMilliseconds));
        if (_brushToolFlyout.Visible && !_brushFlyoutHideTimer.Enabled) _brushFlyoutHideTimer.Start();
    }

    private void UpdateBrushToolFlyoutVisibility()
    {
        if (_brushToolFlyout is null || !_brushToolFlyout.Visible)
        {
            _brushFlyoutHideTimer.Stop();
            return;
        }

        if (_brushFlyoutHideAtUtc != default && DateTime.UtcNow >= _brushFlyoutHideAtUtc) HideBrushToolFlyout();
    }

    private void ShowLineToolFlyout()
    {
        if (_lineToolButton is null || _lineToolFlyout is null || _lineToolButton.Parent is not Control tools) return;
        if (!_lineTools.Any(IsToolVisibleForCurrentContext))
        {
            HideLineToolFlyout();
            return;
        }
        HideShapeToolFlyout();
        HideBrushToolFlyout();
        HideToolPairFlyout(_selectionToolGroup);
        HideToolPairFlyout(_lassoToolGroup);
        HideToolPairFlyout(_transformToolGroup);
        HideToolPairFlyout(_paintToolGroup);
        _lineFlyoutHideAtUtc = default;
        _lineFlyoutHideTimer.Stop();
        if (_lineToolFlyout.Visible) return;
        tools.PerformLayout();
        LayoutToolFlyout(_lineToolFlyout, _lineToolButton);
        _lineToolFlyout.Visible = true;
        _lineToolFlyout.BringToFront();
        RefreshToolButtons();
    }

    private void HideLineToolFlyout()
    {
        _lineFlyoutHideTimer.Stop();
        _lineFlyoutHideAtUtc = default;
        if (_lineToolFlyout is null) return;
        _lineToolFlyout.Visible = false;
    }

    private void ScheduleLineToolFlyoutHideAfter(int delayMilliseconds)
    {
        if (_lineToolFlyout is null) return;
        _lineFlyoutHideAtUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(1, delayMilliseconds));
        StartLineToolFlyoutVisibilityCheck();
    }

    private void StartLineToolFlyoutVisibilityCheck()
    {
        if (_lineToolFlyout is null || !_lineToolFlyout.Visible) return;
        if (!_lineFlyoutHideTimer.Enabled) _lineFlyoutHideTimer.Start();
    }

    private void UpdateLineToolFlyoutVisibility()
    {
        if (_lineToolFlyout is null || !_lineToolFlyout.Visible)
        {
            _lineFlyoutHideTimer.Stop();
            return;
        }

        if (_lineFlyoutHideAtUtc == default || DateTime.UtcNow < _lineFlyoutHideAtUtc) return;
        HideLineToolFlyout();
    }

}
