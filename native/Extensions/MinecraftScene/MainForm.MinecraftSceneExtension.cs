namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    partial void AddNativeExtensionCommands(Action<string, Action> addCommand)
    {
        if (MinecraftSectionImport.IsAvailable(AppContext.BaseDirectory))
            addCommand("Minecraft Scene...", OpenMinecraftSceneExtension);
    }

    partial void InstallNativeExtensionPackage(string path, ref bool installed)
    {
        MinecraftSectionImport.InstallExtensionPackage(path);
        installed = true;
    }

    partial void CreateNativeExtensionInspector(ref Control? panel)
    {
        if (!MinecraftSectionImport.IsAvailable(AppContext.BaseDirectory)) return;
        var generator = new MinecraftSceneExtensionPanel();
        generator.RasterResolver = ResolveBitmapImageRaster;
        generator.GenerateRequested += plan => GenerateMinecraftScene(generator, plan);
        generator.ExitChunkRequested += () => CloseNativeExtensionChunk(restoreTimeline: true);
        // The panel is one of the entry points for the block brush; it switches the workspace tool
        // instead of keeping a second tool state of its own.
        generator.MaterialChanged += material => MinecraftBlockMaterial = material;
        generator.ToolChanged += () => ActivateTool(generator.Tool switch
        {
            MinecraftSceneExtensionPanel.BlockTool.Paint => ToolMode.BlockPaint,
            MinecraftSceneExtensionPanel.BlockTool.Erase => ToolMode.BlockErase,
            _ => ToolMode.Select
        });
        panel = generator;
    }

    private void OpenMinecraftSceneExtension()
    {
        if (!_inspectorPanelOpen) ToggleInspectorPanel();
        RevealInspectorCategory(InspectorCategory.Extension, "Minecraft scene extension");
    }

    partial void RefreshNativeExtensionInspector()
    {
        RefreshNativeExtensionToolbarOptions();
        if (_extensionInspectorPage is not MinecraftSceneExtensionPanel panel) return;
        var scene = IsSceneCompositionContext() ? ActiveScene() : null;
        var (layer, depth) = MinecraftActiveLayer(scene);
        panel.BindBlockEditor(scene?.BlockGrid, layer is null ? null : SceneBlockChunk.DepthLabel(depth));
        // The material choice is shared by every entry point (workspace tool, extension panel and the
        // native tool page), so the panel mirrors the stored value instead of owning it.
        if (scene?.BlockGrid is { } grid)
        {
            if ((uint)_minecraftBlockMaterial >= grid.Palette.Count
                || _project.FindImageAsset(grid.Palette[_minecraftBlockMaterial].AssetId) is null)
                _minecraftBlockMaterial = panel.Material;
            if (panel.Material != _minecraftBlockMaterial) panel.SelectMaterial(_minecraftBlockMaterial);
        }
        if (_tool is ToolMode.BlockPaint or ToolMode.BlockErase)
            panel.SelectTool(_tool == ToolMode.BlockPaint
                ? MinecraftSceneExtensionPanel.BlockTool.Paint
                : MinecraftSceneExtensionPanel.BlockTool.Erase);
        // Inside a chunk the black and white arrows are the locate tool: they only read the grid, so
        // the list falls back to Locate instead of keeping a place or remove choice the arrows cannot
        // perform. Choosing a tool in the panel (or the block icons in the toolbar) is what arms the
        // block brush on the Stage.
        else if (IsSelectionArrow(_tool))
            panel.SelectTool(MinecraftSceneExtensionPanel.BlockTool.Locate);
        if (_minecraftChunkEditor is { } editor && ReferenceEquals(editor.Scene, scene))
            panel.BeginChunkEditing(editor.Chunk);
    }

    partial void HandleNativeExtensionStageClick(MouseEventArgs e, ref bool handled)
    {
        if (!IsSceneCompositionContext() || ActiveScene() is not { BlockGrid: { } grid } scene
            || e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
        var editor = _minecraftChunkEditor;
        if (editor is null)
        {
            handled = TrySelectMinecraftChunk(e);
            return;
        }
        if (!ReferenceEquals(editor.Scene, scene) || !ReferenceEquals(editor.Grid, grid))
        {
            CloseNativeExtensionChunk(restoreTimeline: true);
            return;
        }
        handled = true;
        if (_extensionInspectorPage is not MinecraftSceneExtensionPanel panel) return;
        var blockBrush = e.Button == MouseButtons.Left && _tool is (ToolMode.BlockPaint or ToolMode.BlockErase);
        // Opening the inspector during a brush press can resize the Stage under the pointer.
        if (!blockBrush && (!_inspectorPanelOpen || _inspectorCategory != InspectorCategory.Extension)) OpenMinecraftSceneExtension();
        var (layer, depth) = MinecraftActiveLayer(scene);
        if (_playing || _frame != 0 || !IsScene2DFrontView())
        {
            panel.ReportBlockEdit(UiLocalization.T("Block editing requires the front view at frame 0."));
            return;
        }

        if (!TryGetMinecraftCell(e.Location, grid, out var x, out var y, out var world)
            || SceneBlockChunk.FromCell(x, y, editor.Chunk.Z * SceneBlockChunk.CellCount) != editor.Chunk) return;

        if (e.Button == MouseButtons.Right)
        {
            var candidates = grid.Column(x, y, visibleOnly: false)
                .Where(item => editor.Chunk.Contains(grid, item.Cell) && scene.FindLayer(grid.Layers[item.Cell.Depth]) is not null).ToArray();
            if (candidates.Length == 0) return;
            var menu = new AnimatedContextMenuStrip();
            foreach (var (cell, material) in candidates)
            {
                var label = $"{SceneBlockChunk.DepthLabel(cell.Depth)}  |  {grid.Palette[material].Name}";
                menu.Items.Add(label, null, (_, _) => LocateMinecraftBlock(panel, scene, grid, cell, material));
            }
            // Dispose after the message loop has released the dropdown: disposing inside Closed lets
            // ToolStripManager keep a disposed strip as the active dropdown and the next mouse-down
            // throws ObjectDisposedException while closing it.
            menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(_stage, e.Location);
            return;
        }

        if (!blockBrush && panel.Tool == MinecraftSceneExtensionPanel.BlockTool.Locate)
        {
            foreach (var (cell, material) in grid.Column(x, y, visibleOnly: true, chunkDepth: editor.Chunk.Z))
            {
                var layerIndex = Array.IndexOf(scene.DrawingScene.LayerIds, grid.Layers[cell.Depth]);
                if (layerIndex < 0 || !scene.DrawingScene.IsLayerEffectivelyVisible(layerIndex)) continue;
                if (grid.Palette[material].AssetId is { } assetId && ResolveBitmapImageRaster(assetId) is { } raster)
                {
                    var center = grid.Center(cell);
                    var texX = Math.Clamp((int)((0.5f + (world.X - center.X) / grid.CellSize) * raster.PixelWidth), 0, raster.PixelWidth - 1);
                    var texY = Math.Clamp((int)((0.5f + (world.Y - center.Y) / grid.CellSize) * raster.PixelHeight), 0, raster.PixelHeight - 1);
                    if (raster.Pixels[texY * raster.Stride + texX * 4 + 3] == 0) continue;
                }
                LocateMinecraftBlock(panel, scene, grid, cell, material);
                return;
            }
            panel.ReportBlockEdit(UiLocalization.T("No visible block here."));
            return;
        }

        // Place and Remove both run through the workspace block brush: it owns the stroke and keeps
        // painting while the pointer is down, so one press only seeds the session with the first cell.
        // The arrows never reach this branch — they send the panel back to Locate.
        if (!blockBrush) return;
        var index = layer is null ? -1 : Array.IndexOf(scene.DrawingScene.LayerIds, layer.Id);
        if (index < 0 || scene.DrawingScene.IsLayerEffectivelyLocked(index) || !scene.DrawingScene.IsLayerEffectivelyVisible(index))
        {
            panel.ReportBlockEdit(UiLocalization.T("Select a visible, unlocked block layer in the timeline."));
            return;
        }
        if (editor.IsDepthHidden(depth))
        {
            panel.ReportBlockEdit(string.Format(UiLocalization.T("Depth {0} is hidden in this chunk."), depth));
            return;
        }
        // The brush writes to the layer selected in the timeline, so its per-depth lock is not a
        // reason to refuse the stroke.
        if (_tool == ToolMode.BlockPaint && _minecraftBlockMaterial < 0)
        {
            panel.ReportBlockEdit(UiLocalization.T("Choose a block in the material list first."));
            return;
        }
        if (!BeginMinecraftBlockBrush(scene, grid, editor, depth,
                _tool == ToolMode.BlockErase ? -1 : _minecraftBlockMaterial)) return;
        PaintMinecraftBlockBrushLine(x, y);
    }

    private (SceneLayerDefinition? Layer, int Depth) MinecraftActiveLayer(SceneDefinition? scene)
    {
        if (scene?.BlockGrid is not { } grid || _timeline.Context is not SceneBlockChunkTimeline editor
            || !ReferenceEquals(editor.Scene, scene)
            || editor.Timeline.FindTrack(_timeline.ActiveTrackId ?? "")?.TargetId is not { } id
            || !editor.TryGetDepth(id, out var depth)
            || !grid.Layers.TryGetValue(depth, out var layerId)) return (null, -1);
        return (scene.FindLayer(layerId), depth);
    }

    private void LocateMinecraftBlock(MinecraftSceneExtensionPanel panel, SceneDefinition scene,
        SceneBlockGrid grid, SceneBlockGrid.Cell cell, int material)
    {
        if (!ReferenceEquals(ActiveScene(), scene) || !ReferenceEquals(scene.BlockGrid, grid)) return;
        var timeline = _timeline.Context.Timeline;
        if (timeline.FindTrackByTargetId(SceneBlockChunkTimeline.TargetId(cell.Depth)) is { } track)
            _timeline.ActiveTrackIndex = TrackIndex(timeline, track.Id);
        MinecraftBlockMaterial = material;
        panel.SelectMaterial(material);
        RefreshNativeExtensionInspector();
        ReportMinecraftBlock(panel, grid, cell, material);
    }

    private static void ReportMinecraftBlock(MinecraftSceneExtensionPanel panel, SceneBlockGrid grid,
        SceneBlockGrid.Cell cell, int material) => panel.ReportBlockEdit(string.Format(
        UiLocalization.T("X {0}, Y {1}, depth {2}: {3}"), cell.X, cell.Y, cell.Depth,
        material < 0 ? UiLocalization.T("Empty block cell") : grid.Palette[material].Name));

    /// <summary>
    /// Refreshes the picture after a block edit. A running brush stroke passes
    /// <paramref name="composite"/> false: the stage already draws the scene graph the edit patched in
    /// place, and re-flattening the whole composition per frame is what made the drag lag behind the
    /// pointer. The stroke commit runs the full rebuild.
    /// </summary>
    private void RefreshMinecraftBlockEdit(SceneDefinition scene, bool composite = true)
    {
        _minecraftChunkChanged = true;
        MarkProjectDirty();
        if (!ReferenceEquals(ActiveScene(), scene) || !IsSceneCompositionContext()) return;
        ClearSelection();
        if (composite || !ReferenceEquals(_scene, scene.DrawingScene)) RebuildSceneComposition();
        _timeline.Invalidate();
        _stage.Invalidate();
    }

    private void GenerateMinecraftScene(MinecraftSceneExtensionPanel panel, MinecraftSectionImport.Plan plan)
    {
        CloseNativeExtensionChunk(restoreTimeline: true);
        if (!CommitTextEdit() || (IsSymbolEditing && !ExitSceneSymbolEditing())) return;
        FinishPointerInteractionForContextChange();
        StopPlayback();

        var before = _scenes.ToArray();
        var previousId = ActiveScene()?.Id ?? before[0].Id;
        SceneDefinition scene;
        ImageAssetRestartSnapshot[] assets;
        try
        {
            (scene, assets) = MinecraftSectionImport.CreateScene(_project, plan);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            AppLog.Error("Minecraft scene generation failed", exception);
            panel.ShowGenerationError(exception.Message);
            return;
        }

        var after = _scenes.ToArray();
        var assetIds = assets.Select(asset => asset.Id).ToHashSet(StringComparer.Ordinal);
        PushPanelHistory(new(_project,
            () =>
            {
                ApplySceneListFromHistory(before, previousId);
                _project.RestoreImageAssets(_project.CreateImageAssetRestartSnapshots().Where(asset => !assetIds.Contains(asset.Id)));
                RefreshSharedAssets();
            },
            () =>
            {
                _project.RestoreImageAssets(_project.CreateImageAssetRestartSnapshots().Where(asset => !assetIds.Contains(asset.Id)).Concat(assets));
                ApplySceneListFromHistory(after, scene.Id);
                RefreshSharedAssets();
            }));
        _workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
        SelectScenePreservingHistory(after.Length - 1);
        _stage.SetReferenceViewDirection(ReferenceViewDirection.Front, ReferenceCameraMotion.Immediate);
        RefreshSharedAssets();
        _stage.Fit();
        panel.ShowGenerated(scene.Name);
    }
}
