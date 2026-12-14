using Cell = VectorAnimationEngine.SceneBlockGrid.Cell;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private string? _minecraftModelArchive;

    private void OpenMinecraftBuild3D()
    {
        if (_playing || !IsNativeExtensionToolContext() || !IsScene2DFrontView()
            || _minecraftChunkEditor is not { Grid.SectionDepth: > 0 } editor) return;
        CommitNativeExtensionPointerSession();
        var scene = editor.Scene;
        if (!CanEnterBlockBuilding(scene)) return;
        var firstDepth = editor.Chunk.Z * SceneBlockChunk.CellCount;
        var frame = _frame;
        var drawing = scene.DrawingScene;
        var depthCount = Math.Min(SceneBlockChunk.CellCount, editor.Grid.SectionDepth - firstDepth);
        var available = Enumerable.Range(firstDepth, depthCount).Where(depth =>
        {
            var id = editor.Grid.Layers[depth];
            var layer = Array.IndexOf(drawing.LayerIds, id);
            return layer >= 0 && drawing.IsLayerEffectivelyVisible(layer) && !drawing.IsLayerEffectivelyLocked(layer)
                && IsMinecraftGridExposure(scene, id) && !editor.IsDepthHidden(depth) && !editor.IsDepthLocked(depth);
        }).ToHashSet();
        if (available.Count == 0)
        {
            ModernMessageDialog.Show(this, UiLocalization.T("Select a visible, unlocked block layer in the timeline."),
                UiLocalization.T("3D block building"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var startSequence = _nextUndoSequence;
        var redoCount = 0;
        var grid = MinecraftGridAtPlayhead(scene, editor.Grid);
        using var studio = new MinecraftBlockStudio(grid, editor.Chunk, ResolveBitmapImageRaster, _minecraftBlockMaterial);
        studio.Stroke += Commit;
        studio.History += Replay;
        studio.ArchiveChanged += path => _minecraftModelArchive = path;
        studio.Shown += (_, _) =>
        {
            if (_minecraftModelArchive is { } path) studio.LoadArchive(path);
        };
        studio.ShowDialog(this);
        if (ValidContext())
        {
            MinecraftBlockMaterial = studio.Material;
            RefreshStageLayerContentHighlight();
            _stage.Focus();
        }

        bool ValidContext() => ReferenceEquals(_minecraftChunkEditor, editor) && ReferenceEquals(scene, ActiveScene())
            && ReferenceEquals(scene.BlockGrid, editor.Grid) && _frame == frame && !_playing;

        void Commit(IReadOnlyList<Cell> cells, bool erase)
        {
            if (!ValidContext()) { studio.Close(); return; }
            var material = erase ? -1 : studio.Material;
            if (!erase && (uint)material >= grid.Palette.Count && MinecraftCatalogTexture.Find(material) is null)
            {
                studio.Report("Choose a block in the material list first.");
                return;
            }
            var depth = cells[0].Depth;
            var layerId = grid.Layers[depth];
            // Older sections can have a different source exposure at each depth.
            if (cells.Any(cell => !grid.Contains(cell.X, cell.Y) || !editor.Chunk.Contains(grid, cell)
                || !available.Contains(cell.Depth) || grid.Layers[cell.Depth] != layerId || editor.IsDepthHidden(cell.Depth)
                || editor.IsDepthLocked(cell.Depth) || (grid.Get(cell) >= 0) != erase))
            {
                studio.Report("The stroke crosses a locked or unavailable depth.");
                return;
            }
            _timeline.SelectSingleLayerTarget(SceneBlockChunkTimeline.TargetId(depth), notifyActiveLayerChanged: false);
            if (!CanEditMinecraftDepth(editor, depth))
            {
                studio.Report("Choose a frame that shows an editable block keyframe.");
                return;
            }
            // All cells in one stroke share a source exposure and an undo entry.
            var edits = cells.Select(cell => new MinecraftBlockEditing.CellEdit(cell, material,
                !erase && grid.SupportsSectionDrawing(cell.Depth) ? ReferenceEquals(_minecraftSectionDrawingEditor, editor) : null)).ToArray();
            if (!CommitMinecraftCells(editor, grid, depth, edits))
            {
                studio.Report("Could not edit these blocks. Check the layer, frame and textures.");
                return;
            }
            redoCount = 0;
            Refresh(MinecraftCatalogTexture.Find(material) is null ? studio.Material : _minecraftBlockMaterial);
        }

        bool CanUndo() => _panelCommandUndo.TryPeek(out var entry) && UndoSequence(entry) > startSequence;

        void Replay(bool redo)
        {
            if (!ValidContext()) { studio.Close(); return; }
            if (redo ? redoCount == 0 || !RedoLastEdit() : !CanUndo() || !UndoLastEdit()) return;
            redoCount += redo ? -1 : 1;
            if (!ValidContext()) { studio.Close(); return; }
            var selected = studio.Material;
            if (selected >= editor.Grid.Palette.Count && (MinecraftCatalogTexture.Find(selected) is null
                || redo && (uint)_minecraftBlockMaterial < editor.Grid.Palette.Count
                && MinecraftCatalogTexture.Find(selected)?.Name == editor.Grid.Palette[_minecraftBlockMaterial].Name))
                selected = _minecraftBlockMaterial;
            Refresh(selected);
        }

        void Refresh(int selected)
        {
            grid = MinecraftGridAtPlayhead(scene, editor.Grid);
            studio.Bind(grid, selected, CanUndo(), redoCount > 0);
        }
    }
}
