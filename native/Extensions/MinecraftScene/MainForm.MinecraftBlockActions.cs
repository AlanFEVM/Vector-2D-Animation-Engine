using Cell = VectorAnimationEngine.SceneBlockGrid.Cell;
using CellEdit = VectorAnimationEngine.MinecraftBlockEditing.CellEdit;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private enum BlockAction { None, Pick, Line, Select, Replace, Paste, Move }
    private enum BlockCommand { Copy, Cut, FlipHorizontal, FlipVertical, Delete }
    private sealed record BlockCopy(Size Size, CellEdit[] Blocks);
    private BlockCopy? _minecraftClipboard;
    private BlockAction _minecraftAction;
    private ToolMode _minecraftActionTool;
    private int _minecraftBrushSize = 1;
    private Point? _minecraftBoxStart;
    private Rectangle? _minecraftSelection;
    private int _minecraftSelectionDepth = -1;

    private void WireMinecraftPalette(MinecraftBlockPalette palette)
    {
        palette.BrushSizeChanged += size =>
        {
            if (_minecraftBrushSize == size) return;
            _minecraftBrushSize = size;
            UpdateMinecraftPaletteOptions();
        };
        palette.ActionsRequested += OpenMinecraftActions;
    }

    private void UpdateMinecraftPaletteOptions()
    {
        var caption = _minecraftAction switch
        {
            BlockAction.Pick => "Click a block to sample",
            BlockAction.Line => "Drag a block line",
            BlockAction.Select => "Drag to select blocks",
            BlockAction.Replace => "Click the material to replace",
            BlockAction.Move or BlockAction.Paste => "Click the top-left destination",
            _ => "Block actions"
        };
        _nativeBlockPalette?.SetBrushOptions(_minecraftBrushSize, caption);
        if (_extensionInspectorPage is MinecraftSceneExtensionPanel panel)
            panel.BlockPalette.SetBrushOptions(_minecraftBrushSize, caption);
    }

    private void SetMinecraftAction(BlockAction action)
    {
        if (_minecraftAction == action) return;
        if (action != BlockAction.None && _tool == ToolMode.Hand) ActivateTool(ToolMode.Select);
        _minecraftAction = action;
        _minecraftActionTool = _tool;
        if (action != BlockAction.None && _minecraftChunkEditor is { } editor)
            _minecraftSelectionDepth = MinecraftActiveLayer(editor.Scene).Depth;
        UpdateMinecraftPaletteOptions();
    }

    private void OpenMinecraftActions(Button button)
    {
        if (_minecraftChunkEditor is null) return;
        var menu = new AnimatedContextMenuStrip();
        var selected = _minecraftSelection.HasValue;
        if (_minecraftChunkEditor.Grid.SectionDepth > 0)
            Add("3D block building", OpenMinecraftBuild3D, !_playing && IsScene2DFrontView());
        Add("Sample block (Alt)", () => SetMinecraftAction(BlockAction.Pick));
        Add("Straight line (Shift)", () =>
        {
            if (_tool is not (ToolMode.BlockPaint or ToolMode.BlockErase)) ActivateTool(ToolMode.BlockPaint);
            SetMinecraftAction(BlockAction.Line);
        });
        Add("Select blocks (Ctrl)", () => SetMinecraftAction(BlockAction.Select));
        Add("Add break particles", RequestBlockBreak, CanBreakBlocks());
        Add(selected ? "Replace in selection" : "Replace in chunk depth", () => SetMinecraftAction(BlockAction.Replace));
        menu.Items.Add(new ToolStripSeparator());
        Add("Copy", () => RunMinecraftSelectionCommand(BlockCommand.Copy), selected);
        Add("Cut", () => RunMinecraftSelectionCommand(BlockCommand.Cut), selected);
        Add("Paste", () => SetMinecraftAction(BlockAction.Paste), _minecraftClipboard is not null);
        Add("Move blocks", () => SetMinecraftAction(BlockAction.Move), selected);
        Add("Flip horizontally", () => RunMinecraftSelectionCommand(BlockCommand.FlipHorizontal), selected);
        Add("Flip vertically", () => RunMinecraftSelectionCommand(BlockCommand.FlipVertical), selected);
        Add("Delete", () => RunMinecraftSelectionCommand(BlockCommand.Delete), selected);
        Add("Clear block selection", ClearNativeExtensionSelection, selected || _minecraftAction != BlockAction.None);
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(button, new Point(0, button.Height));

        void Add(string label, Action action, bool enabled = true)
        {
            menu.Items.Add(UiLocalization.T(label), null, (_, _) =>
            {
                _stage.Focus();
                action();
            }).Enabled = enabled;
        }
    }

    private static Rectangle MinecraftChunkCells(SceneBlockChunkTimeline editor)
    {
        const int size = SceneBlockChunk.CellCount;
        var bounds = new Rectangle(editor.Chunk.X * size, editor.Chunk.Y * size, size, size);
        return Rectangle.Intersect(bounds, new Rectangle(0, 0, editor.Grid.Columns, editor.Grid.Rows));
    }

    private Rectangle MinecraftFootprint(SceneBlockChunkTimeline editor, int x, int y, int size)
    {
        var inset = (size - 1) / 2;
        var limits = _minecraftSelection ?? MinecraftChunkCells(editor);
        return Rectangle.Intersect(limits, new Rectangle(x - inset, y - inset, size, size));
    }

    private void CheckMinecraftSelectionContext()
    {
        if (!_minecraftSelection.HasValue && _minecraftAction == BlockAction.None) return;
        if (_minecraftChunkEditor is not { } editor || MinecraftActiveLayer(editor.Scene).Depth != _minecraftSelectionDepth)
            ClearNativeExtensionSelection();
        else if (_minecraftActionTool != _tool) SetMinecraftAction(BlockAction.None);
    }

    partial void ClearNativeExtensionSelection()
    {
        ClearParticleTarget();
        SetMinecraftAction(BlockAction.None);
        EndMinecraftBox();
        if (!_minecraftSelection.HasValue) return;
        _minecraftSelection = null;
        _stage.SetBlockSelection(null, default, -1);
        RefreshParticleInspector();
    }

    private void SetMinecraftBox(SceneBlockChunkTimeline editor, int depth, Rectangle area)
    {
        _particleTarget = null;
        _minecraftSelection = area;
        _minecraftSelectionDepth = depth;
        _stage.SetBlockSelection(editor.Grid, area, depth);
        RefreshParticleInspector();
    }

    private void UpdateMinecraftBox(Point location)
    {
        if (_minecraftChunkEditor is not { } editor || _minecraftBoxStart is not { } start
            || !TryGetMinecraftWorld(location, out var world)) return;
        TryGetMinecraftCell(world, editor.Grid, _minecraftSelectionDepth, out var x, out var y, out _);
        var bounds = MinecraftChunkCells(editor);
        x = Math.Clamp(x, bounds.Left, bounds.Right - 1);
        y = Math.Clamp(y, bounds.Top, bounds.Bottom - 1);
        var area = Rectangle.FromLTRB(Math.Min(start.X, x), Math.Min(start.Y, y),
            Math.Max(start.X, x) + 1, Math.Max(start.Y, y) + 1);
        if (_minecraftSelection != area) SetMinecraftBox(editor, _minecraftSelectionDepth, area);
    }

    private void EndMinecraftBox()
    {
        if (!_minecraftBoxStart.HasValue) return;
        _minecraftBoxStart = null;
        _stage.Capture = false;
    }

    private bool HandleMinecraftBlockAction(SceneBlockChunkTimeline editor, SceneBlockGrid grid, int depth, int x, int y)
    {
        CheckMinecraftSelectionContext();
        var action = IsControlPressed() ? BlockAction.Select : _minecraftAction;
        if (action is BlockAction.None or BlockAction.Line) return false;
        if (!CanEditMinecraftDepth(editor, depth)) return true;
        if (action == BlockAction.Select)
        {
            SetMinecraftAction(BlockAction.None);
            ClearMinecraftBlockBrushCursor();
            _minecraftBoxStart = new(x, y);
            SetMinecraftBox(editor, depth, new Rectangle(x, y, 1, 1));
            _stage.Capture = true;
            return true;
        }
        if (action == BlockAction.Replace)
        {
            var source = grid.Get(new(x, y, depth));
            if (source < 0 || _minecraftBlockMaterial < 0 || source == _minecraftBlockMaterial)
            {
                ReportMinecraftDepthEdit(UiLocalization.T("Choose a different source block on this depth."));
                return true;
            }
            var area = _minecraftSelection ?? MinecraftChunkCells(editor);
            var changes = ReadMinecraftCells(grid, area, depth).Where(edit => edit.Material == source)
                .Select(edit => edit with { Material = _minecraftBlockMaterial }).ToArray();
            if (CommitMinecraftCells(editor, grid, depth, changes)) SetMinecraftAction(BlockAction.None);
            return true;
        }
        if (action != BlockAction.Paste && (action != BlockAction.Move || !_minecraftSelection.HasValue)) return true;
        var moving = action == BlockAction.Move;
        var copy = moving && _minecraftSelection is { } box ? CopyMinecraftCells(grid, box, depth) : _minecraftClipboard;
        if (copy is null) return true;
        var destination = new Rectangle(new Point(x, y), copy.Size);
        if (!MinecraftChunkCells(editor).Contains(destination))
        {
            ReportMinecraftDepthEdit(UiLocalization.T("The whole selection must fit inside this chunk."));
            return true;
        }
        // Read first, then merge by destination so overlapping moves write each cell exactly once.
        var edits = new Dictionary<Cell, CellEdit>();
        if (moving && _minecraftSelection is { } origin)
            foreach (var block in copy.Blocks)
            {
                var cell = new Cell(origin.Left + block.Cell.X, origin.Top + block.Cell.Y, depth);
                edits[cell] = new(cell, -1);
            }
        foreach (var block in copy.Blocks)
        {
            var cell = new Cell(x + block.Cell.X, y + block.Cell.Y, depth);
            edits[cell] = new(cell, block.Material, grid.SupportsSectionDrawing(depth) ? block.CutFace : null);
        }
        if (CommitMinecraftCells(editor, grid, depth, edits.Values.ToArray()))
        {
            SetMinecraftBox(editor, depth, destination);
            SetMinecraftAction(BlockAction.None);
        }
        return true;
    }

    private static IEnumerable<CellEdit> ReadMinecraftCells(SceneBlockGrid grid, Rectangle area, int depth)
    {
        for (var y = area.Top; y < area.Bottom; y++)
        for (var x = area.Left; x < area.Right; x++)
        {
            var cell = new Cell(x, y, depth);
            yield return new(cell, grid.Get(cell), grid.CutFaceOverride(cell));
        }
    }

    private static BlockCopy CopyMinecraftCells(SceneBlockGrid grid, Rectangle box, int depth) =>
        new(box.Size, ReadMinecraftCells(grid, box, depth).Where(edit => edit.Material >= 0)
            .Select(edit => edit with { Cell = new Cell(edit.Cell.X - box.Left, edit.Cell.Y - box.Top, depth) }).ToArray());

    partial void HandleNativeExtensionKey(Keys key, ref bool handled)
    {
        if (key == Keys.Escape && (_minecraftSelection.HasValue || _particleTarget.HasValue || _minecraftAction != BlockAction.None))
        {
            ClearNativeExtensionSelection();
            handled = true;
            return;
        }
        if (_minecraftBlockBrush is not null || _minecraftBoxStart.HasValue) return;
        if (key == (Keys.Control | Keys.V) && _minecraftClipboard is not null)
        {
            SetMinecraftAction(BlockAction.Paste);
            handled = true;
        }
        else if (_minecraftSelection.HasValue && key is (Keys.Control | Keys.C) or (Keys.Control | Keys.X) or Keys.Delete)
        {
            RunMinecraftSelectionCommand(key switch
            {
                Keys.Control | Keys.C => BlockCommand.Copy,
                Keys.Control | Keys.X => BlockCommand.Cut,
                _ => BlockCommand.Delete
            });
            handled = true;
        }
    }

    private void RunMinecraftSelectionCommand(BlockCommand command)
    {
        CheckMinecraftSelectionContext();
        if (_minecraftSelection is not { } area || _minecraftChunkEditor is not { } editor
            || !CanEditMinecraftDepth(editor, _minecraftSelectionDepth)) return;
        SetMinecraftAction(BlockAction.None);
        var depth = _minecraftSelectionDepth;
        var grid = MinecraftGridAtPlayhead(editor.Scene, editor.Grid);
        BlockCopy? copy = null;
        if (command is BlockCommand.Copy or BlockCommand.Cut)
        {
            copy = CopyMinecraftCells(grid, area, depth);
            if (copy.Blocks.Length == 0) return;
            if (command == BlockCommand.Copy)
            {
                _minecraftClipboard = copy;
                return;
            }
        }
        var changes = new List<CellEdit>();
        foreach (var edit in ReadMinecraftCells(grid, area, depth))
        {
            var cell = edit.Cell;
            changes.Add(command switch
            {
                BlockCommand.FlipHorizontal => edit with { Cell = cell with { X = area.Left + area.Right - 1 - cell.X } },
                BlockCommand.FlipVertical => edit with { Cell = cell with { Y = area.Top + area.Bottom - 1 - cell.Y } },
                BlockCommand.Cut or BlockCommand.Delete => new(cell, -1),
                _ => throw new ArgumentOutOfRangeException(nameof(command))
            });
        }
        if (CommitMinecraftCells(editor, grid, depth, changes) && copy is not null) _minecraftClipboard = copy;
    }

    private bool CommitMinecraftCells(SceneBlockChunkTimeline editor, SceneBlockGrid grid, int depth, IReadOnlyList<CellEdit> edits)
    {
        var scene = editor.Scene;
        var changes = edits.Where(edit => grid.Get(edit.Cell) != edit.Material
            || grid.CutFaceOverride(edit.Cell) != edit.CutFace).ToArray();
        if (changes.Length == 0)
        {
            ReportMinecraftDepthEdit(UiLocalization.T("No matching blocks to change."));
            return false;
        }
        BlockImport? import = null;
        if (MinecraftCatalogTexture.Find(changes[0].Material) is { } texture)
        {
            import = ImportMinecraftMaterial(editor.Grid, texture);
            if (import is null) return false;
            for (var i = 0; i < changes.Length; i++) changes[i] = changes[i] with { Material = import.Index };
            grid = MinecraftGridAtPlayhead(scene, editor.Grid);
        }
        var track = scene.Timeline.FindTrackByTargetId(grid.Layers[depth]);
        var owner = track?.EvaluateExposure(_frame).SourceKeyframeFrame ?? -1;
        if (track?.KeyframeAt(owner)?.BlockCel is not null || _timeline.AutoKeyframeEnabled && _frame > 0)
        {
            if (!CommitKeyframedMinecraftStroke(editor, grid, depth, _timeline.AutoKeyframeEnabled ? _frame : owner, changes, import))
            {
                if (import is not null) RollbackMinecraftImport(import);
                return false;
            }
        }
        else
        {
            var before = changes.Select(edit => new CellEdit(edit.Cell, grid.Get(edit.Cell), grid.CutFaceOverride(edit.Cell))).ToArray();
            var project = _project;
            if (!Apply(changes, false))
            {
                if (import is not null) RollbackMinecraftImport(import);
                return false;
            }
            PushMinecraftHistory(import, () => Apply(before, true), () => Apply(changes, true));

            bool Apply(CellEdit[] cells, bool restoring)
            {
                try
                {
                    MinecraftBlockEditing.ApplyCells(project, scene, cells, restoring, ignoreDepthLock: true, exactCutFaces: true);
                }
                catch (InvalidOperationException error)
                {
                    ReportMinecraftDepthEdit(error.Message);
                    return false;
                }
                RefreshMinecraftBlockEdit(scene);
                return true;
            }
        }
        _stage.HideBlockLayerHighlightTemporarily();
        ReportMinecraftDepthEdit(string.Format(UiLocalization.T("Changed {0} block cell(s)."), changes.Length));
        return true;
    }
}
