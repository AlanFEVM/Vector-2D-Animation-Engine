using System.Diagnostics;

namespace VectorAnimationEngine;

// Block brush: one pointer stroke paints or erases every grid cell it crosses at the depth that is
// active in the chunk timeline. The drag itself only moves the cell cursor; the cells land in one
// batch on release, so the stroke costs one lighting and projection pass in total and exactly one
// undo entry, and no scene work can interrupt the pointer.
internal sealed partial class MainForm
{
    private sealed class MinecraftBlockBrush
    {
        public required SceneDefinition Scene { get; init; }
        public required SceneBlockGrid Grid { get; init; }
        public required SceneBlockChunkTimeline Editor { get; init; }
        public int Depth { get; init; }
        public int Material { get; init; }
        public bool? CutFace { get; init; }
        public int LastX { get; set; } = -1;
        public int LastY { get; set; } = -1;
        public List<MinecraftBlockEditing.CellEdit> Pending { get; } = [];
        public HashSet<long> Painted { get; } = [];
    }

    private MinecraftBlockBrush? _minecraftBlockBrush;
    private bool _minecraftBlockBrushPointerActive;
    private (SceneDefinition Scene, int Frame, long Revision, SceneBlockGrid Grid)? _minecraftFrameGrid;

    private SceneBlockGrid MinecraftGridAtPlayhead(SceneDefinition scene, SceneBlockGrid grid)
    {
        var revision = scene.DrawingScene.ActiveContentRevision;
        if (_minecraftFrameGrid is { } cached && ReferenceEquals(cached.Scene, scene)
            && cached.Frame == _frame && cached.Revision == revision) return cached.Grid;
        var resolved = grid.GridAtFrame(scene.Timeline, _frame);
        _minecraftFrameGrid = (scene, _frame, revision, resolved);
        return resolved;
    }
    private int _minecraftBlockBrushTraceCount;
    private int _minecraftBlockMaterial = -1;
    private MinecraftBlockPalette? _nativeBlockPalette;
    private bool _nativeToolPanelHooked;
    private SvgIconButton? _minecraftSectionDrawingButton;
    private SceneBlockChunkTimeline? _minecraftSectionDrawingEditor;

    partial void AddNativeExtensionToolbarOptions(FlowLayoutPanel tools)
    {
        var button = new SvgIconButton(SvgIconKind.Grid)
        {
            Visible = false,
            Enabled = false
        };
        _minecraftSectionDrawingButton = button;
        button.MouseEnter += (_, _) => _toolTip.ShowFor(button, "Section Drawing");
        button.MouseLeave += (_, _) => _toolTip.HideTip();
        button.Click += (_, _) =>
        {
            if (MinecraftSectionDrawingTarget() is not { } editor) return;
            CommitNativeExtensionPointerSession();
            _minecraftSectionDrawingEditor = ReferenceEquals(_minecraftSectionDrawingEditor, editor) ? null : editor;
            RefreshNativeExtensionToolbarOptions();
            _stage.Focus();
        };
        tools.Controls.Add(button);
    }

    private SceneBlockChunkTimeline? MinecraftSectionDrawingTarget()
    {
        if (!IsNativeExtensionToolContext() || _minecraftChunkEditor is not { } editor) return null;
        var (layer, depth) = MinecraftActiveLayer(editor.Scene);
        return layer is not null && editor.Grid.SupportsSectionDrawing(depth) ? editor : null;
    }

    partial void RefreshNativeExtensionToolbarOptions()
    {
        if (_minecraftSectionDrawingButton is not { } button) return;
        var target = MinecraftSectionDrawingTarget();
        if (!ReferenceEquals(_minecraftSectionDrawingEditor, target)) _minecraftSectionDrawingEditor = null;
        button.Visible = IsNativeExtensionToolContext();
        button.Enabled = target is not null;
        button.AccessibleName = UiLocalization.T("Section Drawing");
        var active = _minecraftSectionDrawingEditor is not null;
        UpdateToolbarTogglePresentation(button, active, "Section Drawing");
        button.AccessibleDescription = UiLocalization.T(active ? "On" : "Off");
    }

    internal int MinecraftBlockMaterial
    {
        get => _minecraftBlockMaterial;
        set
        {
            if (_minecraftBlockMaterial == value) return;
            _minecraftBlockMaterial = value;
            RefreshNativeExtensionInspector();
        }
    }

    partial void QueryNativeExtensionToolContext(ref bool available) =>
        available = _minecraftChunkEditor is { } editor
            && ReferenceEquals(ActiveScene(), editor.Scene)
            && IsSceneCompositionContext()
            && !IsSceneMaskEditing();

    partial void HandleNativeExtensionStagePointerMove(MouseEventArgs e, ref bool handled)
    {
        if (_tool is not (ToolMode.BlockPaint or ToolMode.BlockErase))
        {
            ClearMinecraftBlockBrushCursor();
            return;
        }
        if (_minecraftChunkEditor is not { } editor || !IsNativeExtensionToolContext())
        {
            ClearMinecraftBlockBrushCursor();
            return;
        }
        handled = true;
        var (_, depth) = MinecraftActiveLayer(editor.Scene);
        depth = _minecraftBlockBrush?.Depth ?? depth;
        if (_playing || !IsScene2DFrontView() || !editor.Grid.Layers.TryGetValue(depth, out var layerId)
            || !IsMinecraftGridExposure(editor.Scene, layerId))
        {
            CommitMinecraftBlockBrush();
            ClearMinecraftBlockBrushCursor();
            return;
        }
        if (!TryGetMinecraftCell(e.Location, editor.Grid, depth, out var x, out var y, out _)
            || SceneBlockChunk.FromCell(x, y, editor.Chunk.Z * SceneBlockChunk.CellCount) != editor.Chunk)
        {
            ClearMinecraftBlockBrushCursor();
            return;
        }
        // A hidden depth cannot be painted, so the square (and the hidden pointer it stands for) only
        // appears where a press would actually land.
        var target = !editor.IsDepthHidden(depth)
            ? new SceneBlockGrid.Cell(x, y, depth)
            : (SceneBlockGrid.Cell?)null;
        _stage.SetBlockBrushCursor(editor.Grid, target, _tool == ToolMode.BlockErase);
        SetMinecraftBlockBrushPointer(target.HasValue);

        if (_minecraftBlockBrush is not { } brush) return;
        if ((e.Button & MouseButtons.Left) == 0 && (Control.MouseButtons & MouseButtons.Left) == 0)
        {
            // Capture loss: keep what the stroke already painted instead of dropping it silently.
            CommitMinecraftBlockBrush();
            return;
        }
        if ((_minecraftBlockBrushTraceCount++ % 10) == 0)
            StageControl.BrushTrace(
                $"move cell={x},{y} pending={brush.Pending.Count} preview={_stage.BlockBrushPreviewCount}");
        try
        {
            PaintMinecraftBlockBrushLine(x, y);
        }
        catch (Exception error)
        {
            // A throw here would leave the stage's interactive input open and the stage would stop
            // presenting frames while the rest of the window keeps working, so the stroke is dropped
            // instead of propagating.
            StageControl.BrushTrace($"paint failed: {error.GetType().Name}: {error.Message}");
            _minecraftBlockBrush = null;
            _stage.Capture = false;
            _stage.SetBlockBrushStrokeActive(false);
            _stage.ClearBlockBrushPreview();
        }
    }

    partial void HandleNativeExtensionStagePointerUp(MouseEventArgs e, ref bool handled)
    {
        if (_minecraftBlockBrush is null) return;
        CommitMinecraftBlockBrush();
        handled = true;
    }

    partial void CommitNativeExtensionPointerSession()
    {
        CommitMinecraftBlockBrush();
        // A slice queue left running past the session would write into a context that already changed.
        FinishMinecraftBlockBrushCommit();
    }

    partial void ConfigureNativeExtensionToolPanel(ToolContextPanel panel)
    {
        var grid = IsSceneCompositionContext() ? ActiveScene()?.BlockGrid : null;
        if (!IsNativeExtensionToolContext() || grid is null)
        {
            ClearMinecraftBlockBrushCursor();
            panel.SetExtensionTools(false, [], _tool, null, 0);
            return;
        }
        if (!_nativeToolPanelHooked)
        {
            _nativeToolPanelHooked = true;
            panel.ExtensionToolRequested += ActivateTool;
        }
        _nativeBlockPalette ??= CreateNativeBlockPalette();
        _nativeBlockPalette.Bind(grid, ResolveBitmapImageRaster);
        _nativeBlockPalette.Select(_minecraftBlockMaterial);
        panel.SetExtensionTools(true,
            [(ToolMode.BlockPaint, "Block Paint Tool"), (ToolMode.BlockErase, "Block Erase Tool")],
            _tool, _nativeBlockPalette, 196);
    }

    private MinecraftBlockPalette CreateNativeBlockPalette()
    {
        var palette = new MinecraftBlockPalette();
        palette.BlockChosen += material => MinecraftBlockMaterial = material;
        return palette;
    }

    private void ClearMinecraftBlockBrushCursor()
    {
        _stage.SetBlockBrushCursor(null, null, false);
        _stage.ClearBlockBrushPreview();
        SetMinecraftBlockBrushPointer(false);
    }

    /// <summary>
    /// The square snaps to the grid, so it cannot follow the hand inside one cell. A precise pointer
    /// keeps that feedback continuous; without it the quantised square is the only thing on screen and
    /// the tool reads as lagging.
    /// </summary>
    private void SetMinecraftBlockBrushPointer(bool active)
    {
        if (_minecraftBlockBrushPointerActive == active) return;
        _minecraftBlockBrushPointerActive = active;
        if (active) _stage.SetBlockBrushPointerActive(true);
        else ApplyToolCursor();
    }

    partial void HandleNativeExtensionStagePointerLeave() => ClearMinecraftBlockBrushCursor();

    private bool BeginMinecraftBlockBrush(SceneDefinition scene, SceneBlockGrid grid,
        SceneBlockChunkTimeline editor, int depth, int material)
    {
        CommitMinecraftBlockBrush();
        if (material < -1 || material >= grid.Palette.Count) return false;
        _minecraftBlockBrush = new MinecraftBlockBrush
        {
            Scene = scene, Grid = grid, Editor = editor, Depth = depth, Material = material,
            CutFace = material >= 0 && grid.SupportsSectionDrawing(depth)
                ? ReferenceEquals(_minecraftSectionDrawingEditor, editor) : null
        };
        // The stroke owns the pointer until release so a fast drag keeps painting outside the cell
        // it started in.
        _stage.Capture = true;
        _stage.ClearBlockBrushPreview();
        // The layer highlight walks the whole grid for its runs; the stroke does not need that walk on
        // every frame, because the blocks themselves show what changed.
        _stage.SetBlockBrushStrokeActive(true);
        return true;
    }

    private void PaintMinecraftBlockBrushLine(int x, int y)
    {
        if (_minecraftBlockBrush is not { } brush) return;
        var fromX = brush.LastX < 0 ? x : brush.LastX;
        var fromY = brush.LastY < 0 ? y : brush.LastY;
        // The first press has no previous cell, so it seeds the stroke with the cell under the pointer.
        var seed = brush.LastX < 0;
        var cells = new List<SceneBlockGrid.Cell>();
        var dx = Math.Abs(x - fromX);
        var dy = Math.Abs(y - fromY);
        var stepX = fromX <= x ? 1 : -1;
        var stepY = fromY <= y ? 1 : -1;
        var error = dx - dy;
        var currentX = fromX;
        var currentY = fromY;
        while (true)
        {
            if (seed || currentX != fromX || currentY != fromY) AddCell(currentX, currentY);
            if (currentX == x && currentY == y) break;
            var doubled = error * 2;
            if (doubled > -dy) { error -= dy; currentX += stepX; }
            if (doubled < dx) { error += dx; currentY += stepY; }
        }
        brush.LastX = x;
        brush.LastY = y;
        // The trail shows which cells the release will write, since nothing lands while dragging.
        _stage.AddBlockBrushPreviewCells(brush.Grid, cells, _tool == ToolMode.BlockErase);
        QueueMinecraftBlockBrushCells(brush, cells);

        void AddCell(int cellX, int cellY)
        {
            if (!brush.Grid.Contains(cellX, cellY)) return;
            if (SceneBlockChunk.FromCell(cellX, cellY, brush.Editor.Chunk.Z * SceneBlockChunk.CellCount) != brush.Editor.Chunk) return;
            cells.Add(new SceneBlockGrid.Cell(cellX, cellY, brush.Depth));
        }
    }

    /// <summary>
    /// Collects the cells one pointer step crossed. Nothing is written while the drag runs: the stroke
    /// only moves the cell cursor, so no lighting, projection or composition work can interrupt the
    /// pointer. The whole run lands in one batch on release.
    /// </summary>
    private static void QueueMinecraftBlockBrushCells(MinecraftBlockBrush brush, IReadOnlyList<SceneBlockGrid.Cell> cells)
    {
        foreach (var cell in cells)
        {
            if (!brush.Painted.Add(brush.Grid.Encode(cell))) continue;
            var original = brush.Grid.Get(cell);
            if (original == brush.Material
                && (brush.CutFace is not { } cutFace || brush.Grid.IsCrossSectionCell(cell) == cutFace)) continue;
            brush.Pending.Add(new(cell, original, brush.Grid.CutFaceOverride(cell)));
        }
    }

    private sealed class MinecraftBlockBrushCommit
    {
        public required SceneDefinition Scene { get; init; }
        public required List<MinecraftBlockEditing.CellEdit> Cells { get; init; }
        public int Material { get; init; }
        public bool? CutFace { get; init; }
        public int Depth { get; init; }
        public int Index { get; set; }
    }

    // A sweep can cross thousands of cells. Writing them in one call blocks the window while lighting
    // and projection catch up, so the run lands in slices within a small per-frame budget.
    private static readonly TimeSpan MinecraftBlockBrushCommitFrameBudget = TimeSpan.FromMilliseconds(8);
    private const int MinecraftBlockBrushCommitBatch = 256;

    private MinecraftBlockBrushCommit? _minecraftBlockBrushCommit;
    private System.Windows.Forms.Timer? _minecraftBlockBrushCommitTimer;

    private bool ApplyMinecraftBlockBrushBatch(MinecraftBlockBrushCommit commit, int count)
    {
        var edits = new MinecraftBlockEditing.CellEdit[count];
        for (var index = 0; index < count; index++)
            edits[index] = new(commit.Cells[commit.Index + index].Cell, commit.Material, commit.CutFace);
        try
        {
            // The brush writes to the layer selected in the chunk timeline, so a depth lock must not
            // stop the stroke.
            MinecraftBlockEditing.ApplyCells(_project, commit.Scene, edits, ignoreDepthLock: true);
            commit.Index += count;
            return true;
        }
        catch (InvalidOperationException error)
        {
            if (_extensionInspectorPage is MinecraftSceneExtensionPanel panel) panel.ReportBlockEdit(error.Message);
            return false;
        }
    }

    private void ReportMinecraftBlockBrushProgress(int count, int material, int depth)
    {
        if (_extensionInspectorPage is not MinecraftSceneExtensionPanel panel) return;
        panel.ReportBlockEdit(material < 0
            ? string.Format(UiLocalization.T("Erased {0} block(s) at depth {1}."), count, depth)
            : string.Format(UiLocalization.T("Placed {0} block(s) at depth {1}."), count, depth));
    }

    private void CommitMinecraftBlockBrush()
    {
        // The square stays on screen after release: the pointer is still over the cell it just edited,
        // and swapping the pointer on every click would flicker.
        if (_minecraftBlockBrush is not { } brush) return;
        _stage.Capture = false;
        _stage.SetBlockBrushStrokeActive(false);
        _minecraftBlockBrush = null;
        FinishMinecraftBlockBrushCommit();
        if (brush.Pending.Count == 0)
        {
            _stage.ClearBlockBrushPreview();
            return;
        }
        var track = brush.Scene.Timeline.FindTrackByTargetId(brush.Grid.Layers[brush.Depth]);
        var owner = track?.EvaluateExposure(_frame).SourceKeyframeFrame ?? -1;
        if (track?.KeyframeAt(owner)?.BlockCel is not null || _timeline.AutoKeyframeEnabled && _frame > 0)
        {
            CommitKeyframedMinecraftStroke(brush, _timeline.AutoKeyframeEnabled ? _frame : owner);
            return;
        }
        var pending = new List<MinecraftBlockEditing.CellEdit>(brush.Pending);
        brush.Pending.Clear();
        StageControl.BrushTrace($"commit cells={pending.Count} material={brush.Material} depth={brush.Depth}");
        _minecraftBlockBrushCommit = new()
        {
            Scene = brush.Scene,
            Cells = pending,
            Material = brush.Material,
            CutFace = brush.CutFace,
            Depth = brush.Depth
        };
        AdvanceMinecraftBlockBrushCommit();
    }

    private void CommitKeyframedMinecraftStroke(MinecraftBlockBrush brush, int frame)
    {
        _stage.ClearBlockBrushPreview();
        var scene = brush.Scene;
        var drawing = scene.DrawingScene;
        var before = drawing.CreateSnapshot();
        try
        {
            var source = frame == _frame ? brush.Grid : scene.BlockGrid!.GridAtFrame(scene.Timeline, frame);
            MinecraftBlockEditing.ApplyKeyframedStroke(_project, scene, source, frame, brush.Depth,
                brush.Pending.Select(edit => new MinecraftBlockEditing.CellEdit(edit.Cell, brush.Material, brush.CutFace)).ToArray());
        }
        catch (InvalidOperationException error)
        {
            Restore(before);
            if (_extensionInspectorPage is MinecraftSceneExtensionPanel panel) panel.ReportBlockEdit(error.Message);
            return;
        }
        var after = drawing.CreateSnapshot();
        RefreshMinecraftBlockEdit(scene);
        PushPanelHistory(new(_project, () => Restore(before), () => Restore(after)));
        ReportMinecraftBlockBrushProgress(brush.Pending.Count, brush.Material, brush.Depth);

        void Restore(VectorSceneSnapshot snapshot)
        {
            drawing.RestoreSnapshot(snapshot);
            RefreshMinecraftBlockEdit(scene);
        }
    }

    private void AdvanceMinecraftBlockBrushCommit()
    {
        if (_minecraftBlockBrushCommit is not { } commit) return;
        var started = Stopwatch.GetTimestamp();
        while (commit.Index < commit.Cells.Count)
        {
            var take = Math.Min(MinecraftBlockBrushCommitBatch, commit.Cells.Count - commit.Index);
            if (!ApplyMinecraftBlockBrushBatch(commit, take))
            {
                FinishMinecraftBlockBrushCommit(applyRemaining: false);
                return;
            }
            // The stroke patches the scene in place; the full composition rebuild waits for the end.
            RefreshMinecraftBlockEdit(commit.Scene, composite: false);
            if (Stopwatch.GetElapsedTime(started) >= MinecraftBlockBrushCommitFrameBudget) break;
        }
        if (commit.Index < commit.Cells.Count)
        {
            StageControl.BrushTrace($"batch index={commit.Index} total={commit.Cells.Count}");
            ScheduleMinecraftBlockBrushCommit();
            return;
        }
        FinishMinecraftBlockBrushCommit();
    }

    private void ScheduleMinecraftBlockBrushCommit()
    {
        if (_minecraftBlockBrushCommitTimer is null)
        {
            _minecraftBlockBrushCommitTimer = new() { Interval = 16 };
            _minecraftBlockBrushCommitTimer.Tick += (_, _) => AdvanceMinecraftBlockBrushCommit();
        }
        _minecraftBlockBrushCommitTimer.Start();
    }

    /// <summary>
    /// Lands whatever is left of a pointer stroke right now. Called when the pending slices would
    /// otherwise outlive their context: a new stroke, a closed chunk, or a pointer session change.
    /// </summary>
    private void FinishMinecraftBlockBrushCommit(bool applyRemaining = true)
    {
        _minecraftBlockBrushCommitTimer?.Stop();
        if (_minecraftBlockBrushCommit is not { } commit) return;
        _minecraftBlockBrushCommit = null;
        StageControl.BrushTrace($"finish remaining={commit.Cells.Count - commit.Index} total={commit.Cells.Count}");
        if (applyRemaining && commit.Index < commit.Cells.Count)
            ApplyMinecraftBlockBrushBatch(commit, commit.Cells.Count - commit.Index);
        // The trail is real blocks now, so the preview has nothing left to mark.
        _stage.ClearBlockBrushPreview();
        if (commit.Index == 0) return;
        RefreshMinecraftBlockEdit(commit.Scene);
        var project = _project;
        var scene = commit.Scene;
        var changes = commit.Cells.Take(commit.Index).ToArray();
        var material = commit.Material;
        var cutFace = commit.CutFace;
        PushPanelHistory(new(project,
            () => Restore(changes),
            () => Restore(changes.Select(change => new MinecraftBlockEditing.CellEdit(change.Cell, material, cutFace)).ToArray())));
        if (commit.Index == commit.Cells.Count) ReportMinecraftBlockBrushProgress(changes.Length, material, commit.Depth);

        void Restore(MinecraftBlockEditing.CellEdit[] cells)
        {
            try
            {
                MinecraftBlockEditing.ApplyCells(project, scene, cells, restoring: true);
            }
            catch (InvalidOperationException error)
            {
                if (_extensionInspectorPage is MinecraftSceneExtensionPanel panel) panel.ReportBlockEdit(error.Message);
                return;
            }
            RefreshMinecraftBlockEdit(scene);
        }
    }
}
