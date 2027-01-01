namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private readonly bool _minecraftExtensionEnabled = MinecraftSectionImport.IsExtensionEnabled;

    partial void AddNativeExtensionCommands(ToolStripMenuItem extensions)
    {
        SceneEnvironmentPainter.SurfaceEffect = MinecraftSectionImport.Effect.Value;
        var minecraft = new ToolStripMenuItem("Minecraft Scene") { DropDown = new AnimatedContextMenuStrip() };
        var options = new ToolStripMenuItem("Extension Options…", null, (_, _) => OpenMinecraftSceneExtension());
        var weather = new ToolStripMenuItem("Weather texture folder…", null, (_, _) => ChooseWeatherTextures());
        var resetWeather = new ToolStripMenuItem("Use extension weather textures", null, (_, _) =>
            ChangeMinecraftExtension(() => File.Delete(MinecraftSectionImport.WeatherFolderSetting)));
        var toggle = new ToolStripMenuItem("Close Extension", null, (_, _) =>
            ChangeMinecraftExtension(() => MinecraftSectionImport.SetExtensionEnabled(!MinecraftSectionImport.IsExtensionEnabled)));
        var remove = new ToolStripMenuItem("Remove from Engine", null, (_, _) =>
        {
            if (ModernMessageDialog.Show(this, UiLocalization.T("Remove the installed Minecraft Scene extension?"),
                UiLocalization.T("Remove from Engine"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            ChangeMinecraftExtension(MinecraftSectionImport.RemoveInstalledExtension);
        });
        minecraft.DropDownItems.AddRange([options, weather, resetWeather, toggle, remove]);
        extensions.DropDownItems.Add(minecraft);
        extensions.DropDownOpening += (_, _) =>
            minecraft.Available = MinecraftSectionImport.IsAvailable(AppContext.BaseDirectory);
        minecraft.DropDownOpening += (_, _) =>
        {
            var enabled = MinecraftSectionImport.IsExtensionEnabled;
            options.Enabled = enabled && _extensionInspectorPage is not null;
            weather.Enabled = enabled && MinecraftSectionImport.Effect.Value is { UsesTextures: true };
            resetWeather.Available = weather.Enabled && File.Exists(MinecraftSectionImport.WeatherFolderSetting);
            toggle.Text = enabled ? "Close Extension" : "Enable Extension";
            remove.Enabled = MinecraftSectionImport.HasInstalledExtension;
        };
    }

    private void ChooseWeatherTextures()
    {
        using var picker = new FolderBrowserDialog
        {
            Description = UiLocalization.T("Choose the textures folder containing environment and particle."),
            UseDescriptionForTitle = true, ShowNewFolderButton = false
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        if (!MinecraftSectionImport.Effect.Value!.CanResolveTextures(name =>
            MinecraftSectionImport.ReadEffectTexture(picker.SelectedPath, name)))
        {
            ModernMessageDialog.Show(this, UiLocalization.T("The folder is missing required weather PNGs or contains invalid images."),
                UiLocalization.T("Minecraft Scene"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        ChangeMinecraftExtension(() =>
        {
            var path = MinecraftSectionImport.WeatherFolderSetting;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var staging = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(staging, picker.SelectedPath);
                File.Move(staging, path, overwrite: true);
            }
            finally { File.Delete(staging); }
        });
    }

    private void ChangeMinecraftExtension(Action change)
    {
        var title = UiLocalization.T("Minecraft Scene");
        try
        {
            change();
            ModernMessageDialog.Show(this, UiLocalization.T("Restart the editor to apply the extension change."),
                title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ModernMessageDialog.Show(this, UiLocalization.T("Could not update the Minecraft Scene extension.")
                + Environment.NewLine + exception.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    partial void InstallNativeExtensionPackage(string path, ref bool installed)
    {
        MinecraftSectionImport.InstallExtensionPackage(path);
        installed = true;
    }

    partial void QueryNativeExtensionInstalled(ref bool installed) =>
        installed = MinecraftSectionImport.IsAvailable(AppContext.BaseDirectory);

    partial void CreateNativeExtensionInspector(ref Control? panel)
    {
        if (!_minecraftExtensionEnabled || !MinecraftSectionImport.IsAvailable(AppContext.BaseDirectory)) return;
        var generator = new MinecraftSceneExtensionPanel();
        generator.RasterResolver = ResolveBitmapImageRaster;
        WireMinecraftPalette(generator.BlockPalette);
        generator.GenerateRequested += plan => GenerateMinecraftScene(generator, plan);
        generator.ExitChunkRequested += () => CloseNativeExtensionChunk(restoreTimeline: true);
        generator.BreakRequested += RequestBlockBreak;
        // The panel is one of the entry points for the block brush; it switches the workspace tool
        // instead of keeping a second tool state of its own.
        generator.MaterialChanged += ChooseMinecraftPaintMaterial;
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
        CheckMinecraftSelectionContext();
        if (_extensionInspectorPage is not MinecraftSceneExtensionPanel panel) return;
        var scene = IsSceneCompositionContext() ? ActiveScene() : null;
        var (layer, depth) = MinecraftActiveLayer(scene);
        panel.BindBlockEditor(scene?.BlockGrid, layer is null ? null : SceneBlockChunk.DepthLabel(depth));
        // The material choice is shared by every entry point (workspace tool, extension panel and the
        // native tool page), so the panel mirrors the stored value instead of owning it.
        if (scene?.BlockGrid is { } grid)
        {
            if (MinecraftCatalogTexture.Find(_minecraftBlockMaterial) is null
                && ((uint)_minecraftBlockMaterial >= grid.Palette.Count
                    || _project.FindImageAsset(grid.Palette[_minecraftBlockMaterial].AssetId) is null))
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
        if (scene?.BlockGrid is { } activeGrid) RefreshMinecraftMaterialOrder(activeGrid);
        RefreshParticleInspector();
    }

    partial void HandleNativeExtensionStageClick(MouseEventArgs e, ref bool handled)
    {
        if (!_minecraftExtensionEnabled || !IsSceneCompositionContext() || IsBlockSceneLayerEditing()
            || ActiveScene() is not { BlockGrid: { } grid } scene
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
        var (_, depth) = MinecraftActiveLayer(scene);
        if (_playing || !IsScene2DFrontView())
        {
            panel.ReportBlockEdit(UiLocalization.T("Stop playback and switch to the front view to edit blocks."));
            return;
        }

        // Resolve the click before opening the inspector can resize the Stage.
        if (!TryGetMinecraftCell(e.Location, grid, depth, out var x, out var y, out var world)
            || SceneBlockChunk.FromCell(x, y, editor.Chunk.Z * SceneBlockChunk.CellCount) != editor.Chunk)
        {
            if (e.Button == MouseButtons.Left) _stage.HideBlockLayerHighlightTemporarily();
            return;
        }

        var pick = e.Button == MouseButtons.Left && (IsAltPressed() || _minecraftAction == BlockAction.Pick);
        if (!blockBrush && !pick && _minecraftAction == BlockAction.None && !IsControlPressed()
            && (!_inspectorPanelOpen || _inspectorCategory is not (InspectorCategory.Extension or InspectorCategory.Particles))) OpenMinecraftSceneExtension();
        grid = MinecraftGridAtPlayhead(scene, grid);

        if (e.Button == MouseButtons.Right)
        {
            var candidates = grid.Column(x, y, visibleOnly: false)
                .Where(item => editor.Chunk.Contains(grid, item.Cell)
                    && scene.FindLayer(grid.Layers[item.Cell.Depth]) is not null
                    && IsMinecraftGridExposure(scene, grid.Layers[item.Cell.Depth])).ToArray();
            if (candidates.Length == 0) return;
            var menu = new AnimatedContextMenuStrip();
            foreach (var (cell, material) in candidates)
            {
                var name = MinecraftBlockNames.DisplayName(grid.Palette[material].Name);
                var label = $"{SceneBlockChunk.DepthLabel(cell.Depth)}  |  {name}";
                menu.Items.Add(label, null, (_, _) => LocateMinecraftBlock(panel, scene, editor.Grid, cell, material));
            }
            // Dispose after the message loop has released the dropdown: disposing inside Closed lets
            // ToolStripManager keep a disposed strip as the active dropdown and the next mouse-down
            // throws ObjectDisposedException while closing it.
            menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(_stage, e.Location);
            return;
        }

        if (!pick && HandleMinecraftBlockAction(editor, grid, depth, x, y)) return;
        if (pick || !blockBrush && (IsSelectionArrow(_tool) || panel.Tool == MinecraftSceneExtensionPanel.BlockTool.Locate))
        {
            foreach (var (cell, material) in grid.Column(x, y, visibleOnly: true, chunkDepth: editor.Chunk.Z))
            {
                var layerIndex = Array.IndexOf(scene.DrawingScene.LayerIds, grid.Layers[cell.Depth]);
                if (layerIndex < 0 || !scene.DrawingScene.IsLayerEffectivelyVisible(layerIndex)
                    || !IsMinecraftGridExposure(scene, grid.Layers[cell.Depth])) continue;
                if (grid.Palette[material].AssetId is { } assetId && ResolveBitmapImageRaster(assetId) is { } raster)
                {
                    var center = grid.Center(cell);
                    var texX = Math.Clamp((int)((0.5f + (world.X - center.X) / grid.CellSize) * raster.PixelWidth), 0, raster.PixelWidth - 1);
                    var texY = Math.Clamp((int)((0.5f + (world.Y - center.Y) / grid.CellSize) * raster.PixelHeight), 0, raster.PixelHeight - 1);
                    if (raster.Pixels[texY * raster.Stride + texX * 4 + 3] == 0) continue;
                }
                if (pick)
                {
                    if (_minecraftAction == BlockAction.Pick) SetMinecraftAction(BlockAction.None);
                    MinecraftBlockMaterial = material;
                    _stage.ShowBlockLayerHighlightImmediately();
                    ReportMinecraftBlock(panel, grid, cell, material);
                    return;
                }
                // Switching depth can reset the fade, so remember the state at mouse-down.
                var restoreTint = _stage.BlockLayerHighlightRecovering;
                LocateMinecraftBlock(panel, scene, editor.Grid, cell, material);
                if (restoreTint) _stage.ShowBlockLayerHighlightImmediately();
                else if (cell.Depth != depth && grid.Get(new(x, y, depth)) < 0)
                    _stage.HideBlockLayerHighlightTemporarily();
                return;
            }
            _stage.HideBlockLayerHighlightTemporarily();
            ClearParticleTarget();
            panel.ReportBlockEdit(UiLocalization.T("No visible block here."));
            return;
        }

        // Place and Remove both run through the workspace block brush: it owns the stroke and keeps
        // painting while the pointer is down, so one press only seeds the session with the first cell.
        // The arrows never reach this branch — they send the panel back to Locate.
        if (!blockBrush || !CanEditMinecraftDepth(editor, depth)) return;
        if (_tool == ToolMode.BlockPaint && _minecraftBlockMaterial < 0)
        {
            panel.ReportBlockEdit(UiLocalization.T("Choose a block in the material list first."));
            return;
        }
        if (!BeginMinecraftBlockBrush(scene, grid, editor, depth,
                _tool == ToolMode.BlockErase ? -1 : _minecraftBlockMaterial)) return;
        PaintMinecraftBlockBrushLine(x, y);
    }

    private bool CanEditMinecraftDepth(SceneBlockChunkTimeline editor, int depth)
    {
        var scene = editor.Scene;
        var grid = editor.Grid;
        var (layer, activeDepth) = MinecraftActiveLayer(scene);
        if (_playing || !IsScene2DFrontView() || activeDepth != depth) return false;
        var index = layer is null ? -1 : Array.IndexOf(scene.DrawingScene.LayerIds, layer.Id);
        if (index < 0 || scene.DrawingScene.IsLayerEffectivelyLocked(index) || !scene.DrawingScene.IsLayerEffectivelyVisible(index))
        {
            ReportMinecraftDepthEdit(UiLocalization.T("Select a visible, unlocked block layer in the timeline."));
            return false;
        }
        if (!IsMinecraftGridExposure(scene, grid.Layers[depth]))
        {
            ReportMinecraftDepthEdit(UiLocalization.T("Choose a frame that shows an editable block keyframe."));
            return false;
        }
        if (editor.IsDepthHidden(depth))
        {
            ReportMinecraftDepthEdit(string.Format(UiLocalization.T("Depth {0} is hidden in this chunk."), depth));
            return false;
        }
        // The brush writes to the layer selected in the timeline, so its per-depth lock is not a
        // reason to refuse the stroke.
        return true;
    }

    // Legacy grids own the base Cel. Animated block Cels keep their own cell data.
    private bool IsMinecraftGridExposure(SceneDefinition scene, string layerId)
    {
        if (_frame == 0) return true;
        var track = scene.Timeline.FindTrackByTargetId(layerId);
        if (track is null) return false;
        var exposure = track.EvaluateExposure(_frame);
        return exposure.HasContent && (exposure.SourceKeyframeFrame == 0
            || track.KeyframeAt(exposure.SourceKeyframeFrame)?.BlockCel is not null);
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
        RememberParticleTarget(cell);
        RefreshNativeExtensionInspector();
        ReportMinecraftBlock(panel, grid, cell, material);
    }

    private static void ReportMinecraftBlock(MinecraftSceneExtensionPanel panel, SceneBlockGrid grid,
        SceneBlockGrid.Cell cell, int material) => panel.ReportBlockEdit(string.Format(
        UiLocalization.T("X {0}, Y {1}, depth {2}: {3}"), cell.X, cell.Y, cell.Depth,
        material < 0 ? UiLocalization.T("Empty block cell") : MinecraftBlockNames.DisplayName(grid.Palette[material].Name)));

    /// <summary>
    /// Refreshes the picture after a block edit. A running brush stroke passes
    /// <paramref name="composite"/> false: the stage already draws the scene graph the edit patched in
    /// place, and re-flattening the whole composition per frame is what made the drag lag behind the
    /// pointer. The stroke commit runs the full rebuild.
    /// </summary>
    private void RefreshMinecraftBlockEdit(SceneDefinition scene, bool composite = true)
    {
        _minecraftFrameGrid = null;
        _minecraftChunkChanged = true;
        MarkProjectDirty();
        if (!ReferenceEquals(ActiveScene(), scene) || !IsSceneCompositionContext()) return;
        if (composite && scene.BlockGrid is { } grid) RefreshMinecraftMaterialOrder(grid);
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
