using System.Diagnostics;
using System.Numerics;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private RectangleF? _blockChunkOutline;
    private SceneBlockChunk? _blockChunkFocus;
    private (SceneBlockGrid Grid, string LayerId, int? Depth, SceneBlockChunk? Chunk)? _blockLayerHighlight;
    private (VectorScene Scene, int Frame, long Geometry, long Content, long Presentation, long Placement)? _blockLayerHighlightKey;
    private readonly List<RectangleF> _blockLayerHighlightRuns = [];
    private readonly List<RectangleF> _blockLayerOccludedRuns = [];
    private readonly System.Windows.Forms.Timer _blockOccludedPulseTimer = new() { Interval = 40 };
    private Color _blockLayerBaseColor = Color.Empty;
    private long _blockOccludedPulseStartedAt;
    private int _blockOccludedPaintedAlpha = -1;
    private long _blockOccludedDiagTickAt;
    private const int BlockOccludedFadeMilliseconds = 1200;
    private const int BlockOccludedPauseMilliseconds = 3000;
    private const int BlockOccludedBaseAlpha = 88;
    /// <summary>
    /// Hide the layer tint briefly after release so the edited blocks are easy to inspect.
    /// </summary>
    private const int BlockLayerResumeDelayMilliseconds = 1500;
    private const int BlockLayerFadeInMilliseconds = 900;
    private long _blockBrushHoldUntil;
    private long _blockLayerFadeStartedAt;

    /// <summary>Placed cells keep the flat layer tint; covered cells breathe between that tint and nothing.</summary>
    internal Color BlockLayerHighlightColor =>
        Color.FromArgb(BlockLayerScaledAlpha(BlockOccludedBaseAlpha), _blockLayerBaseColor);
    internal Color BlockLayerOccludedColor =>
        Color.FromArgb(BlockLayerScaledAlpha(BlockOccludedAlpha()), _blockLayerBaseColor);

    // The timer starts the fade and clears the hold together, avoiding a full-tint frame in between.
    private bool BlockLayerHighlightSuspended => _blockBrushHoldUntil != 0;

    /// <summary>Fade-in factor of the overlay, 1 once the pause is over.</summary>
    private double BlockLayerFadeIn()
    {
        if (_blockLayerFadeStartedAt == 0) return 1;
        var elapsed = Stopwatch.GetElapsedTime(_blockLayerFadeStartedAt).TotalMilliseconds;
        if (elapsed >= BlockLayerFadeInMilliseconds)
        {
            // Hand over to the breathe from its full end, so the overlay arrives at the flat tint it
            // had before the stroke and only then starts breathing.
            _blockLayerFadeStartedAt = 0;
            _blockOccludedPulseStartedAt = Stopwatch.GetTimestamp();
            return 1;
        }
        return elapsed / BlockLayerFadeInMilliseconds;
    }

    private int BlockLayerScaledAlpha(int alpha)
    {
        var fade = BlockLayerFadeIn();
        if (_blockLayerFadeStartedAt != 0) alpha = BlockOccludedBaseAlpha;
        return fade >= 1 ? alpha : (int)Math.Round(alpha * fade);
    }

    internal Color BlockChunkEditingVeil => Color.FromArgb(SymbolEditingVeilAlpha, Color.White);
    internal SceneBlockGrid? BlockChunkGrid => _referenceSceneDefinition?.BlockGrid;
    internal int? HeldBlockPlaybackFrame { get; set; }
    internal int? HeldBlockScrubFrame { get; set; }
    internal bool CanPlayBlockSceneDirectly => _referenceSceneDefinition is { } definition
        && ReferenceEquals(Scene, definition.DrawingScene)
        && !RendersReferenceProjection && !ShotWorkspacePreviewActive
        && (definition.BlockGrid is not null
            || Scene.TryGetBitmapObjectData(0, out var bitmap) && bitmap.BlockGridKey is >= 0)
        && definition.Instances.Count == 0
        && !definition.Layers.Any(layer => layer.Kind == SceneLayerKind.Mask
            || !string.IsNullOrWhiteSpace(layer.MaskLayerId));
    internal bool BlockChunkEditing { get; private set; }
    internal bool BlockChunkIsolationActive => _blockChunkFocus.HasValue && !RenderingCanvasOutput;

    internal void SetBlockChunkFocus(SceneBlockChunk? chunk)
    {
        if (_blockChunkFocus == chunk) return;
        _blockChunkFocus = chunk;
        Invalidate();
    }

    /// <summary>
    /// Slab isolation of the opened chunk. A hidden depth opens a hole through the focused chunk, so
    /// the slabs behind it stay in the picture: the hole then shows the terrain that the main scene
    /// will show, not the backdrop. The block-tile cache reuses this rule so editing a chunk can keep
    /// the batched path instead of falling back to one draw per block.
    /// </summary>
    internal bool TryGetBlockChunkIsolation(out SceneBlockGrid grid, out SceneBlockChunk focus)
    {
        grid = null!;
        focus = default;
        if (!BlockChunkIsolationActive || _blockChunkFocus is not { } chunk || BlockChunkGrid is not { } blocks
            || blocks.HasHiddenDepth(chunk)) return false;
        grid = blocks;
        focus = chunk;
        return true;
    }

    /// <summary>True when the cell belongs to a sibling slab of the opened chunk's footprint.</summary>
    internal static bool IsOtherSlabOfFocusedChunk(SceneBlockChunk focus, int cellX, int cellY, int depth)
    {
        var placed = SceneBlockChunk.FromCell(cellX, cellY, depth);
        return placed.X == focus.X && placed.Y == focus.Y && placed.Z != focus.Z;
    }

    private bool IsOtherSlabInFocusedChunk(VectorScene scene, int objectIndex)
    {
        if (!TryGetBlockChunkIsolation(out var grid, out var focus)
            || !scene.TryGetBitmapObjectData(objectIndex, out var bitmap) || bitmap.BlockGridKey is not >= 0) return false;
        var cell = grid.Decode(bitmap.BlockGridKey.Value);
        return IsOtherSlabOfFocusedChunk(focus, cell.X, cell.Y, cell.Depth);
    }

    internal void SetBlockChunkOutline(RectangleF? bounds, bool editing = false)
    {
        if (_blockChunkOutline == bounds && BlockChunkEditing == editing) return;
        _blockChunkOutline = bounds;
        BlockChunkEditing = editing;
        InvalidateOverlay();
    }

    internal bool TryGetBlockChunkEditingMask(Span<PointF> points) =>
        BlockChunkEditing && !RenderingCanvasOutput && TryGetBlockChunkOutline(points);

    internal bool TryGetBlockChunkOutline(Span<PointF> points)
        => _blockChunkOutline is { } bounds && TryProjectBlockBounds(bounds, points);

    internal bool TryProjectBlockBounds(RectangleF bounds, Span<PointF> points)
    {
        if (RendersReferenceProjection && Reference2DViewDirection != ReferenceViewDirection.Front) return false;
        points[0] = new(bounds.Left, bounds.Top);
        points[1] = new(bounds.Right, bounds.Top);
        points[2] = new(bounds.Right, bounds.Bottom);
        points[3] = new(bounds.Left, bounds.Bottom);
        for (var i = 0; i < 4; i++)
        {
            var point = points[i];
            if (RendersReferenceProjection)
            {
                if (!TryProjectScenePosition(new Vector3(point.X, point.Y, 0), out points[i], out _))
                    return false;
            }
            else points[i] = WorldToScreen(point.X, point.Y);
        }
        return true;
    }

    private readonly record struct BlockBrushCursor(SceneBlockGrid Grid, RectangleF Bounds, bool Erase);

    private (SceneBlockGrid Grid, RectangleF Bounds, int Frame)? _blockSelection;

    internal void SetBlockSelection(SceneBlockGrid? grid, Rectangle cells, int depth)
    {
        _blockSelection = grid is null ? null : (grid, BlockCellBounds(grid, cells, depth), Frame);
        InvalidateOverlay();
    }

    internal bool TryProjectBlockSelection(Span<PointF> corners) =>
        BlockChunkEditing && !RenderingCanvasOutput && !PlaybackActive && _blockSelection is { } selection
        && Frame == selection.Frame && ReferenceEquals(BlockChunkGrid, selection.Grid)
        && TryProjectBlockBounds(selection.Bounds, corners);

    private static RectangleF BlockCellBounds(SceneBlockGrid grid, Rectangle cells, int depth)
    {
        var center = grid.ArtworkCenter(new(cells.X, cells.Y, depth));
        var size = grid.CellSize;
        return new(center.X - size / 2, center.Y - size / 2, cells.Width * size, cells.Height * size);
    }

    private BlockBrushCursor? _blockBrushCursor;

    /// <summary>
    /// The cell the block brush would hit right now. The overlay draws its square with a cross, so the
    /// exact grid cell a press would paint or erase is visible before the stroke starts.
    /// </summary>
    internal void SetBlockBrushCursor(SceneBlockGrid? grid, SceneBlockGrid.Cell? cell, bool erase, Rectangle? footprint = null)
    {
        var next = grid is null || cell is not { } target
            ? (BlockBrushCursor?)null
            : new BlockBrushCursor(grid, BlockCellBounds(grid, footprint ?? new Rectangle(target.X, target.Y, 1, 1), target.Depth), erase);
        if (Nullable.Equals(_blockBrushCursor, next)) return;
        _blockBrushCursor = next;
        InvalidateOverlay();
    }

    internal bool TryGetBlockBrushCursor(out RectangleF bounds, out bool erase)
    {
        bounds = default;
        erase = false;
        if (_blockBrushCursor is not { } cursor || RenderingCanvasOutput || PlaybackActive
            || !ReferenceEquals(BlockChunkGrid, cursor.Grid)) return false;
        erase = cursor.Erase;
        bounds = cursor.Bounds;
        return true;
    }

    private readonly List<RectangleF> _blockBrushPreview = [];
    private readonly HashSet<long> _blockBrushPreviewKeys = [];
    private readonly Queue<long> _blockBrushPreviewOrder = [];
    private SceneBlockGrid? _blockBrushPreviewGrid;
    private bool _blockBrushPreviewErase;
    private System.Windows.Forms.Timer? _blockBrushPreviewTimer;
    private long _blockBrushPreviewRepaintAt;
    // A trail overlay that already failed once stands down: repeating the failure would abort every
    // stage frame and freeze the stage while the rest of the window keeps working.
    private bool _blockBrushPreviewGdiFailed;

    // A drag adds cells much faster than frames can be drawn, and every marked cell costs a square plus
    // a cross in the overlay path. Both the repaint rate and the marked run are capped, and the run
    // keeps its newest cells: one long sweep would otherwise queue unbounded work and the window stops
    // answering.
    private const int BlockBrushPreviewLimit = 256;
    private static readonly TimeSpan BlockBrushPreviewInterval = TimeSpan.FromMilliseconds(16);

    /// <summary>
    /// Marks the cells a drag has already crossed. A stroke writes nothing until release, so this
    /// trail is the only thing that shows which cells the release will change.
    /// </summary>
    internal void AddBlockBrushPreviewCells(SceneBlockGrid grid, IReadOnlyList<SceneBlockGrid.Cell> cells, bool erase)
    {
        if (cells.Count == 0) return;
        if (!ReferenceEquals(_blockBrushPreviewGrid, grid)) ClearBlockBrushPreview();
        _blockBrushPreviewGrid = grid;
        _blockBrushPreviewErase = erase;
        var size = grid.CellSize;
        var half = size * .5f;
        var changed = false;
        foreach (var cell in cells)
        {
            var key = grid.Encode(cell);
            if (!_blockBrushPreviewKeys.Add(key)) continue;
            var center = grid.ArtworkCenter(cell);
            _blockBrushPreview.Add(new(center.X - half, center.Y - half, size, size));
            _blockBrushPreviewOrder.Enqueue(key);
            changed = true;
        }
        while (_blockBrushPreview.Count > BlockBrushPreviewLimit && _blockBrushPreviewOrder.Count > 0)
        {
            _blockBrushPreviewKeys.Remove(_blockBrushPreviewOrder.Dequeue());
            _blockBrushPreview.RemoveAt(0);
        }
        if (changed) RequestBlockBrushPreviewRepaint();
    }

    /// <summary>
    /// Coalesces the redraw of one drag step. The stroke keeps adding cells while the previous frame
    /// draws, so an immediate repaint per step would build a backlog nobody can catch up with.
    /// </summary>
    private void RequestBlockBrushPreviewRepaint()
    {
        var now = Stopwatch.GetTimestamp();
        if (_blockBrushPreviewRepaintAt != 0
            && Stopwatch.GetElapsedTime(_blockBrushPreviewRepaintAt) < BlockBrushPreviewInterval)
        {
            ScheduleBlockBrushPreviewRepaint();
            return;
        }
        _blockBrushPreviewRepaintAt = now;
        InvalidateOverlay();
    }

    private void ScheduleBlockBrushPreviewRepaint()
    {
        if (_blockBrushPreviewTimer is null)
        {
            _blockBrushPreviewTimer = new() { Interval = 16 };
            _blockBrushPreviewTimer.Tick += (_, _) =>
            {
                _blockBrushPreviewTimer?.Stop();
                _blockBrushPreviewRepaintAt = Stopwatch.GetTimestamp();
                InvalidateOverlay();
            };
        }
        _blockBrushPreviewTimer.Stop();
        _blockBrushPreviewTimer.Start();
    }

    internal void ClearBlockBrushPreview()
    {
        if (_blockBrushPreview.Count == 0 && _blockBrushPreviewGrid is null) return;
        _blockBrushPreview.Clear();
        _blockBrushPreviewKeys.Clear();
        _blockBrushPreviewOrder.Clear();
        _blockBrushPreviewGrid = null;
        InvalidateOverlay();
    }

    /// <summary>
    /// Diagnostic trace for the block brush. The editor writes no log file when it is started without
    /// the launcher arguments, so a freeze there leaves no evidence at all; this drops a small file next
    /// to the binary so a reported freeze can be located.
    /// </summary>
    internal static void BrushTrace(string message)
    {
        try
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "brush-trace");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "trace.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch
        {
            // Tracing must never be the reason the editor fails.
        }
    }

    internal int BlockBrushPreviewCount => _blockBrushPreview.Count;

    internal bool TryGetBlockBrushPreview(out IReadOnlyList<RectangleF> cells, out bool erase)
    {
        cells = _blockBrushPreview;
        erase = _blockBrushPreviewErase;
        return _blockBrushPreview.Count != 0 && !RenderingCanvasOutput && !PlaybackActive
            && ReferenceEquals(BlockChunkGrid, _blockBrushPreviewGrid);
    }

    private Cursor? _blockBrushPointerCursor;
    private int _blockBrushPointerCursorDpi;
    private bool _blockBrushStrokeActive;

    /// <summary>
    /// Precise pointer for the block brush: a small crosshair whose hotspot is the exact point, so the
    /// pointing feedback stays continuous at the system cursor rate. The grid square alone quantises
    /// every move to a cell, and with nothing else on screen that quantisation is the whole feedback,
    /// which reads as the tool lagging behind the hand. Callers restore the tool cursor through
    /// ApplyToolCursor.
    /// </summary>
    internal void SetBlockBrushPointerActive(bool active)
    {
        if (!active) return;
        var dpi = DeviceDpi;
        if (_blockBrushPointerCursor is null || _blockBrushPointerCursorDpi != dpi)
        {
            _blockBrushPointerCursorDpi = dpi;
            _blockBrushPointerCursor = CreateBlockBrushPointerCursor(dpi / 96f);
        }
        if (!ReferenceEquals(Cursor, _blockBrushPointerCursor)) Cursor = _blockBrushPointerCursor;
    }

    /// <summary>
    /// A new stroke restores the layer tint immediately, even during the previous stroke's fade-in.
    /// </summary>
    internal void SetBlockBrushStrokeActive(bool active)
    {
        if (_blockBrushStrokeActive == active) return;
        _blockBrushStrokeActive = active;
        if (active) ShowBlockLayerHighlightImmediately();
        else HideBlockLayerHighlightTemporarily();
    }

    internal bool BlockLayerHighlightRecovering => BlockLayerHighlightSuspended || _blockLayerFadeStartedAt != 0;

    internal void ShowBlockLayerHighlightImmediately()
    {
        _blockBrushHoldUntil = 0;
        _blockLayerFadeStartedAt = 0;
        InvalidateOverlay();
    }

    internal void HideBlockLayerHighlightTemporarily()
    {
        _blockBrushHoldUntil = Stopwatch.GetTimestamp()
            + Stopwatch.Frequency * BlockLayerResumeDelayMilliseconds / 1000;
        _blockLayerFadeStartedAt = 0;
        EnsureBlockOccludedPulse();
        InvalidateOverlay();
    }

    private static Cursor CreateBlockBrushPointerCursor(float scale)
    {
        // Two-tone crosshair with a centre gap: reads on light and dark terrain, and its hotspot is
        // the exact point, so it never looks offset from the cell the square marks.
        var unit = Math.Max(1, (int)Math.Round(scale));
        var arm = 5 * unit;
        var gap = 1 * unit;
        var size = arm * 2 + 1;
        var center = arm;
        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            using var halo = new Pen(Color.FromArgb(230, Color.White), unit + 2);
            using var core = new Pen(Color.FromArgb(255, Color.Black), unit);
            for (var pass = 0; pass < 2; pass++)
            {
                var pen = pass == 0 ? halo : core;
                graphics.DrawLine(pen, center - arm, center, center - gap, center);
                graphics.DrawLine(pen, center + gap, center, center + arm, center);
                graphics.DrawLine(pen, center, center - arm, center, center - gap);
                graphics.DrawLine(pen, center, center + gap, center, center + arm);
            }
        }
        // The icon handle stays alive with the cached cursor, so no DestroyIcon ordering can free a
        // cursor that is still in use.
        return new Cursor(bitmap.GetHicon());
    }

    internal void SetBlockLayerHighlight(SceneBlockGrid grid, string layerId, int? depth, SceneBlockChunk? chunk,
        Color color, bool preserveLayerOutline = false)
    {
        if (!preserveLayerOutline) ClearLayerContentOutline();
        var next = (grid, layerId, depth, chunk);
        if (_blockLayerHighlight == next && _blockLayerBaseColor.ToArgb() == color.ToArgb()) return;
        ClearBlockLayerHighlight();
        _blockLayerHighlight = next;
        _blockLayerHighlightKey = null;
        _blockLayerBaseColor = Color.FromArgb(255, color);
        EnsureBlockOccludedPulse();
        InvalidateOverlay();
    }

    /// <summary>
    /// Covered cells breathe by alpha alone: they start on the same flat tint the placed cells use,
    /// fade all the way to nothing, wait while fully transparent, then fade back. Alpha stays
    /// continuous, so the only still moments are the intended pause at zero.
    /// </summary>
    private int BlockOccludedAlpha()
    {
        // A stopped cycle shows nothing: the base tint is only the first frame of a running breathe.
        if (_blockOccludedPulseStartedAt == 0) return 0;
        var elapsed = Stopwatch.GetElapsedTime(_blockOccludedPulseStartedAt).TotalMilliseconds;
        var fade = (double)BlockOccludedFadeMilliseconds;
        var phase = elapsed % (fade * 2 + BlockOccludedPauseMilliseconds);
        if (phase < fade) return (int)Math.Round(BlockOccludedBaseAlpha * (1 - phase / fade));
        if (phase < fade + BlockOccludedPauseMilliseconds) return 0;
        return (int)Math.Round(BlockOccludedBaseAlpha * ((phase - fade - BlockOccludedPauseMilliseconds) / fade));
    }

    private void EnsureBlockOccludedPulse()
    {
        if (_disposingResources || _blockOccludedPulseTimer.Enabled || !IsHandleCreated)
        {
            if (!_blockOccludedPulseTimer.Enabled)
                AppLog.Info($"block-occluded: not starting (disposing={_disposingResources}, handle={IsHandleCreated})");
            return;
        }
        _blockOccludedPulseStartedAt = Stopwatch.GetTimestamp();
        _blockOccludedPaintedAlpha = -1;
        _blockOccludedPulseTimer.Start();
        AppLog.Info($"block-occluded: pulse started (visible={Visible})");
    }

    private void StopBlockOccludedPulse(string reason = "")
    {
        _blockOccludedPulseStartedAt = 0;
        _blockOccludedPaintedAlpha = -1;
        if (!_blockOccludedPulseTimer.Enabled) return;
        _blockOccludedPulseTimer.Stop();
        AppLog.Info($"block-occluded: pulse stopped ({reason})");
        InvalidateOverlay();
    }

    private void TickBlockOccludedPulse()
    {
        if (_disposingResources || _blockLayerHighlight is null)
        {
            StopBlockOccludedPulse("no highlight");
            return;
        }
        // Pointer updates repaint the tint during a stroke. Pause timer-driven redraws until release.
        if (_blockBrushStrokeActive) return;
        if (_blockBrushHoldUntil != 0)
        {
            // Keep the overlay hidden for a moment after the release, then bring it back by breathing.
            if (Stopwatch.GetTimestamp() < _blockBrushHoldUntil) return;
            _blockBrushHoldUntil = 0;
            _blockLayerFadeStartedAt = Stopwatch.GetTimestamp();
            _blockOccludedPaintedAlpha = -1;
            InvalidateOverlay();
            return;
        }
        // Pausing in place keeps the cycle running; only a missing highlight ends it. Otherwise a
        // single hidden frame or capture would freeze the cells on the base tint for good.
        if (!Visible || !IsHandleCreated || Capture || RenderingCanvasOutput || PlaybackActive)
        {
            if (Stopwatch.GetElapsedTime(_blockOccludedDiagTickAt).TotalSeconds >= 2)
            {
                _blockOccludedDiagTickAt = Stopwatch.GetTimestamp();
                AppLog.Info($"block-occluded: tick idles (visible={Visible}, handle={IsHandleCreated}, capture={Capture}, canvas={RenderingCanvasOutput}, playback={PlaybackActive})");
            }
            return;
        }
        // Repaint only when the fade actually changes something; the pause stays free of redraw work.
        var alpha = BlockOccludedAlpha();
        if (_blockLayerFadeStartedAt == 0 && alpha == _blockOccludedPaintedAlpha) return;
        _blockOccludedPaintedAlpha = alpha;
        InvalidateOverlay();
    }

    internal void ClearBlockLayerHighlight()
    {
        StopBlockOccludedPulse();
        _blockBrushHoldUntil = 0;
        _blockLayerFadeStartedAt = 0;
        if (_blockLayerHighlight is null) return;
        _blockLayerHighlight = null;
        _blockLayerHighlightKey = null;
        _blockLayerHighlightRuns.Clear();
        _blockLayerOccludedRuns.Clear();
        InvalidateOverlay();
    }

    internal IReadOnlyList<RectangleF> GetBlockLayerHighlightRuns()
    {
        if (RenderingCanvasOutput || PlaybackActive || BlockLayerHighlightSuspended || !BlockLayerHighlightInFrontView
            || _blockLayerHighlight is not { } target || !ReferenceEquals(BlockChunkGrid, target.Grid))
            return [];

        UpdateBlockLayerRuns(target);
        if (_blockLayerOccludedRuns.Count > 0) EnsureBlockOccludedPulse();
        return _blockLayerHighlightRuns;
    }

    /// <summary>
    /// Columns of the highlighted layer whose blocks all project no face, because nearer terrain covers
    /// them. They breathe between the layer tint and full transparency.
    /// </summary>
    internal IReadOnlyList<RectangleF> GetBlockLayerOccludedRuns()
    {
        if (RenderingCanvasOutput || PlaybackActive || BlockLayerHighlightSuspended || BlockChunkIsolationActive
            || !BlockLayerHighlightInFrontView
            || _blockLayerHighlight is not { } target || !ReferenceEquals(BlockChunkGrid, target.Grid))
            return [];
        var layerIndex = Array.IndexOf(Scene.LayerIds, target.LayerId);
        if (layerIndex < 0 || !Scene.ShouldRenderLayerContent(layerIndex)) return [];

        UpdateBlockLayerRuns(target);
        if (_blockLayerOccludedRuns.Count > 0) EnsureBlockOccludedPulse();
        else if (_blockLayerFadeStartedAt == 0) StopBlockOccludedPulse();
        return _blockLayerOccludedRuns;
    }

    /// <summary>
    /// Screen columns of the highlighted layer split by what the picture shows. A column keeps the flat
    /// tint when one of the layer's blocks sits in front of the nearest opaque block of that column;
    /// otherwise nearer terrain covers the layer completely and the column breathes instead. Splitting
    /// them keeps the two overlays from stacking, so the fade can reach full transparency.
    /// </summary>
    private void UpdateBlockLayerRuns(
        (SceneBlockGrid Grid, string LayerId, int? Depth, SceneBlockChunk? Chunk) target)
    {
        var grid = target.Grid;
        var frame = HeldBlockScrubFrame ?? Frame;
        var key = (Scene, frame, Scene.GeometryRevision, Scene.ActiveContentRevision,
            Scene.LayerPresentationRevision, grid.PlacementRevision);
        if (_blockLayerHighlightKey == key) return;
        var offset = grid.LayerOffset(target.LayerId);
        var blockers = new Dictionary<int, int>();
        var highlighted = new Dictionary<int, int>();
        foreach (var (cell, material) in grid.VisibleCellsAtFrame(_referenceSceneDefinition!.DrawingScene.Timeline, frame))
        {
            var column = cell.Y * grid.Columns + cell.X;
            if (grid.Palette[material].Occludes && grid.LayerOffset(cell.Depth) == offset
                && cell.Depth < blockers.GetValueOrDefault(column, int.MaxValue)) blockers[column] = cell.Depth;
            if (IsTargetLayerCell(target, grid, cell) && cell.Depth < highlighted.GetValueOrDefault(column, int.MaxValue))
                highlighted[column] = cell.Depth;
        }
        var placed = new HashSet<int>();
        var covered = new HashSet<int>();
        foreach (var (column, depth) in highlighted)
        {
            if (depth <= blockers.GetValueOrDefault(column, int.MaxValue)) placed.Add(column);
            else covered.Add(column);
        }
        _blockLayerHighlightRuns.Clear();
        _blockLayerOccludedRuns.Clear();
        AppendRuns(grid, offset, placed, _blockLayerHighlightRuns);
        AppendRuns(grid, offset, covered, _blockLayerOccludedRuns);
        _blockLayerHighlightKey = key;
    }

    private static bool IsTargetLayerCell(
        (SceneBlockGrid Grid, string LayerId, int? Depth, SceneBlockChunk? Chunk) target, SceneBlockGrid grid,
        SceneBlockGrid.Cell cell) =>
        grid.Layers.TryGetValue(cell.Depth, out var layerId) && layerId == target.LayerId
        && (target.Depth is not { } depth || depth == cell.Depth)
        && (target.Chunk is not { } chunk || SceneBlockChunk.FromCell(cell.X, cell.Y, cell.Depth) == chunk);

    private static void AppendRuns(SceneBlockGrid grid, PointF offset, HashSet<int> cells, List<RectangleF> runs)
    {
        var ordered = cells.ToArray();
        Array.Sort(ordered);
        for (var i = 0; i < ordered.Length; i++)
        {
            var x = ordered[i] % grid.Columns;
            var y = ordered[i] / grid.Columns;
            var width = 1;
            while (i + 1 < ordered.Length && x + width < grid.Columns && ordered[i + 1] == ordered[i] + 1)
            {
                i++;
                width++;
            }
            runs.Add(new((x - grid.Columns * .5f) * grid.CellSize + offset.X,
                (y - grid.Rows * .5f) * grid.CellSize + offset.Y, width * grid.CellSize, grid.CellSize));
        }
    }

    private bool BlockLayerHighlightInFrontView =>
        ReferenceDimension == SceneDimension.TwoD
        && (!UsesReferenceProjection || Reference2DViewDirection == ReferenceViewDirection.Front);
}
