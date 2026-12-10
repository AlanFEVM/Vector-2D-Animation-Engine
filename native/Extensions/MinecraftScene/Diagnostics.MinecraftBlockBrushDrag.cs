using System.Diagnostics;
using System.Numerics;

namespace VectorAnimationEngine;

// TEMPORARY DIAGNOSTIC: reproduces a block brush drag on a dense terrain fixture and times the
// pointer step, the repaint the step triggers, and the release commit. Remove after diagnosis.
internal static partial class Benchmark
{
    internal static void RunMinecraftBlockBrushDragDiagnostic()
    {
        // The default harness forces the software fallback; probe the hardware path here.
        Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", null);
        var temporary = Directory.CreateTempSubdirectory("v2d-brush-drag-");
        try
        {
            const int side = 48;
            var blocks = new List<object>();
            for (var x = 0; x < side; x++)
            for (var y = 0; y < side; y++)
            {
                var height = 6 + (x * 7 + y * 13) % 26;
                for (var z = 0; z < height; z++)
                    blocks.Add(new { x, y, z, id = "test:stone" });
            }
            var path = Path.Combine(temporary.FullName, "drag-terrain.json");
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                bounds = new { minX = 0, minY = 0, minZ = 0, maxX = side - 1, maxY = side - 1, maxZ = 63 },
                front = "maxZ",
                blocks
            }));
            using (var image = new Bitmap(2, 2))
            {
                using (var graphics = Graphics.FromImage(image)) graphics.Clear(Color.Gray);
                image.Save(Path.Combine(temporary.FullName, "stone.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            var project = new VectorProject();
            var plan = MinecraftSectionImport.Prepare(path, temporary.FullName, "", 16, true, default, editable: true);
            var (scene, _) = MinecraftSectionImport.CreateScene(project, plan);
            var grid = scene.BlockGrid ?? throw new InvalidOperationException("Missing chunk grid.");
            Console.WriteLine($"[diag] blocks={grid.Count} columns={grid.Columns}x{grid.Rows} "
                + $"sectionDepth={grid.SectionDepth} lightDepth={grid.LightDepth} "
                + $"objects={scene.DrawingScene.ObjectCount}");

            var drawing = scene.DrawingScene;
            var negativeKeys = 0;
            var alphaNotOpaque = 0;
            var notSquare = 0;
            var angled = 0;
            var broken = 0;
            var contours = 0;
            var missingKey = 0;
            for (var index = 0; index < drawing.ObjectCount; index++)
            {
                if (!drawing.TryGetBitmapObjectData(index, out var data)) { missingKey++; continue; }
                if (data.BlockGridKey is < 0) negativeKeys++;
                if ((uint)drawing.Argb[index] >> 24 != 255) alphaNotOpaque++;
                if (drawing.Width[index] != drawing.Height[index]) notSquare++;
                if (drawing.Angle[index] != 0) angled++;
                if (data.IsBrokenApart) broken++;
                if (data.VisibleContours is not null) contours++;
            }
            Console.WriteLine($"[diag] tile_eligibility negativeKeys={negativeKeys} alphaNotOpaque={alphaNotOpaque} "
                + $"notSquare={notSquare} angled={angled} broken={broken} contours={contours} nonBitmap={missingKey} "
                + $"layerEffects={drawing.HasDisplayLayerEffects}");

            using var form = new MainForm
            {
                ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000)
            };
            form.Show();
            Application.DoEvents();
            ((System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_timer").GetValue(form)!).Stop();
            RequireMethod(typeof(MainForm), "LoadProjectDocument", [typeof(VectorProject), typeof(string)])
                .Invoke(form, [project, ""]);
            var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
            tabs.SelectedView = WorkspaceView.SceneEditor;
            RequireMethod(typeof(MainForm), "SelectScenePreservingHistory", [typeof(int)])
                .Invoke(form, [project.Scenes.ToList().IndexOf(scene)]);
            var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
            var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
            var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
            stage.SetReferenceViewDirection(ReferenceViewDirection.Front, ReferenceCameraMotion.Immediate);
            stage.Fit();
            RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
            var frontDepth = grid.Layers.Keys.OrderBy(key => key).First();
            Require(timeline.SelectSingleLayerTarget(grid.Layers[frontDepth]),
                "Could not select the block layer before opening the chunk.");
            var opened = SceneBlockChunk.FromCell(20, 20, frontDepth);
            var bounds = opened.Bounds(grid);
            var center = new PointF(bounds.X + 8.5f * grid.CellSize, bounds.Y + 8.5f * grid.CellSize);
            var click = Point.Round(stage.WorldToScreen(center.X, center.Y));
            if (stage.UsesReferenceProjection
                && stage.TryProjectScenePosition(new Vector3(center.X, center.Y, 0), out var projected, out _))
                click = Point.Round(projected);
            Require(stage.ClientRectangle.Contains(click), $"Opened chunk must be on screen. click:{click}");

            PaintStage(stage);
            Console.WriteLine($"[diag] stage_conditions reference={stage.RendersReferenceProjection} "
                + $"spatialFront={stage.UsesSpatialFrontProjection} retainNav={stage.CanRetainReferenceNavigation} "
                + $"rotation={stage.PlanarCanvasRotation} playback={stage.PlaybackActive} "
                + $"underlay={stage.UnderlayScene is not null} onion={stage.OnionSkinScene is not null} "
                + $"dragPreview={stage.DragPreviewScene is not null} selMoveFeedback={stage.SelectionMoveFeedbackActive} "
                + $"selDragPreview={stage.SelectionDragPreviewActive} "
                + $"requiresObjRenderer={stage.RequiresObjectRendererForDragPreview(drawing)} "
                + $"distortions={stage.SceneHasDistortionsForRendering(drawing)} "
                + $"maskClips={stage.HasSceneCompositionMaskClips(drawing)} "
                + $"masks={stage.CompositionMasksFor(drawing) is not null} dpi={stage.DeviceDpi}");
            var baselineWatch = Stopwatch.StartNew();
            PaintStage(stage);
            baselineWatch.Stop();
            Console.WriteLine($"[diag] baseline_paint_ms={baselineWatch.Elapsed.TotalMilliseconds:0.0} "
                + $"direct2d={stage.LastFrameUsedDirect2D} tiles={stage.LastStats.TileDraws} "
                + $"drawn={stage.LastStats.DrawnObjects} tileBuilds={renderer.BlockTileCacheBuilds} "
                + $"baseReuses={renderer.LastBaseFrameCacheReuses} baseBuilds={renderer.LastBaseFrameCacheBuilds} "
                + $"baseFailure={renderer.LastBaseFrameCacheFailure ?? "none"} "
                + $"gpu={renderer.HardwareAccelerationActive}");
            var sampleAsset = grid.Palette.Select(item => item.AssetId).First(id => id is not null)!;
            Console.WriteLine($"[diag] sampling={stage.BitmapImageSampling(sampleAsset)} "
                + $"decode={stage.TryDecodeBitmapImage(sampleAsset, out var sampleRaster)} "
                + $"raster={(sampleRaster is null ? "null" : $"{sampleRaster.PixelWidth}x{sampleRaster.PixelHeight}")}");
            var prepare = RequireMethod(typeof(Direct2DStageRenderer), "PrepareBlockTiles", [typeof(StageControl)]);
            var tilesResult = prepare.Invoke(renderer, [stage]);
            var targetValue = RequireField(typeof(Direct2DStageRenderer), "_target").GetValue(renderer);
            Console.WriteLine($"[diag] prepare_tiles={(tilesResult is null ? "null" : tilesResult.GetType().Name)} "
                + $"rejected={(RequireField(typeof(Direct2DStageRenderer), "_rejectedBlockTiles").GetValue(renderer) is not null)} "
                + $"target={targetValue?.GetType().FullName ?? "null"} "
                + $"assetKey={stage.TryGetBitmapImageKey(sampleAsset, out var assetKey)}");

            var openWatch = Stopwatch.StartNew();
            RequireMethod(typeof(MainForm), "StageMouseDoubleClick", [typeof(object), typeof(MouseEventArgs)])
                .Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 2, click.X, click.Y, 0)]);
            openWatch.Stop();
            Application.DoEvents();
            var innerWatch = Stopwatch.StartNew();
            PaintStage(stage);
            innerWatch.Stop();
            Console.WriteLine($"[diag] open_chunk_ms={openWatch.Elapsed.TotalMilliseconds:0.0} "
                + $"inner_paint_ms={innerWatch.Elapsed.TotalMilliseconds:0.0} chunk={opened} "
                + $"tiles={stage.LastStats.TileDraws} drawn={stage.LastStats.DrawnObjects} "
                + $"tileBuilds={renderer.BlockTileCacheBuilds}");

            var material = -1;
            for (var index = 0; index < grid.Palette.Count && material < 0; index++)
                if (grid.Palette[index].AssetId is not null) material = index;
            Require(material >= 0, "No textured material available.");
            form.MinecraftBlockMaterial = material;
            RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.BlockPaint]);
            Application.DoEvents();

            var depth = opened.Z * SceneBlockChunk.CellCount;
            var firstX = opened.X * SceneBlockChunk.CellCount;
            var firstY = opened.Y * SceneBlockChunk.CellCount;
            var row = -1;
            for (var candidate = firstY; candidate < firstY + SceneBlockChunk.CellCount && row < 0; candidate++)
            {
                var empty = true;
                for (var offset = 0; offset < SceneBlockChunk.CellCount && empty; offset++)
                    if (grid.Get(new SceneBlockGrid.Cell(firstX + offset, candidate, depth)) >= 0) empty = false;
                if (empty) row = candidate;
            }
            Require(row >= 0, "Could not find an empty row inside the opened chunk.");
            var startCell = new SceneBlockGrid.Cell(firstX + 1, row, depth);
            Point ScreenOf(SceneBlockGrid.Cell cell)
            {
                var world = grid.Center(cell);
                var point = stage.WorldToScreen(world.X, world.Y);
                if (stage.UsesReferenceProjection
                    && stage.TryProjectScenePosition(new Vector3(world.X, world.Y, 0), out var projectedPoint, out _))
                    point = projectedPoint;
                return Point.Round(point);
            }

            var downPoint = ScreenOf(startCell);
            var stageMouseDown = RequireMethod(typeof(MainForm), "StageMouseDown", [typeof(object), typeof(MouseEventArgs)]);
            var stageMouseMove = RequireMethod(typeof(MainForm), "StageMouseMove", [typeof(object), typeof(MouseEventArgs)]);
            var stageMouseUp = RequireMethod(typeof(MainForm), "StageMouseUp", [typeof(object), typeof(MouseEventArgs)]);

            var handlerTimes = new List<double>();
            var paintTimes = new List<double>();
            var stepWatch = Stopwatch.StartNew();
            stageMouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, downPoint.X, downPoint.Y, 0)]);
            Application.DoEvents();
            PaintStage(stage);
            stepWatch.Stop();
            Console.WriteLine($"[diag] press_ms={stepWatch.Elapsed.TotalMilliseconds:0.0} "
                + $"stroke={(RequireField(typeof(MainForm), "_minecraftBlockBrush").GetValue(form) is not null)} "
                + $"pending={PendingCount()} tiles={stage.LastStats.TileDraws} "
                + $"builds={renderer.BlockTileCacheBuilds} drawn={stage.LastStats.DrawnObjects} "
                + $"prepare={(prepare.Invoke(renderer, [stage]) is null ? "null" : "cache")} "
                + $"rejected={(RequireField(typeof(Direct2DStageRenderer), "_rejectedBlockTiles").GetValue(renderer) is not null)}");
            var softwareCheck = RequireMethod(typeof(Direct2DStageRenderer),
                "RequiresSoftwareLayerCompositing", [typeof(StageControl), typeof(SceneShotSettings?)],
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var distortionCheck = RequireMethod(typeof(Direct2DStageRenderer),
                "RequiresSoftwareDistortion", [typeof(StageControl), typeof(bool)]);
            var shotSettings = stage.ShotWorkspacePreviewActive ? stage.ShotFramingGizmoSettings : (SceneShotSettings?)null;
            Console.WriteLine($"[diag] press_flags isolated={drawing.RequiresIsolatedLayerCompositing} "
                + $"software={softwareCheck.Invoke(null, [stage, shotSettings])} "
                + $"distortion={distortionCheck.Invoke(renderer, [stage, true])}");

            const int steps = 40;            for (var offset = 1; offset <= steps; offset++)
            {
                var cell = startCell with { X = startCell.X + offset };
                var movePoint = ScreenOf(cell);
                var moveWatch = Stopwatch.StartNew();
                stageMouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, movePoint.X, movePoint.Y, 0)]);
                moveWatch.Stop();
                handlerTimes.Add(moveWatch.Elapsed.TotalMilliseconds);
                var paintWatch = Stopwatch.StartNew();
                PaintStage(stage);
                paintWatch.Stop();
                paintTimes.Add(paintWatch.Elapsed.TotalMilliseconds);
                if (offset <= 4)
                    Console.WriteLine($"[diag] step{offset}_ms={paintWatch.Elapsed.TotalMilliseconds:0.0} "
                        + $"tiles={stage.LastStats.TileDraws} drawn={stage.LastStats.DrawnObjects} "
                        + $"builds={renderer.BlockTileCacheBuilds} d2d={stage.LastFrameUsedDirect2D} "
                        + $"path={renderer.LastSceneDrawPath} shot={stage.ShotWorkspacePreviewActive} "
                        + $"rejected={(RequireField(typeof(Direct2DStageRenderer), "_rejectedBlockTiles").GetValue(renderer) is not null)} "
                        + $"selectionDragPreview={stage.SelectionDragPreviewActive} "
                        + $"selMoveFeedback={stage.SelectionMoveFeedbackActive}");
            }
            var endPoint = ScreenOf(startCell with { X = startCell.X + steps });
            var pendingBeforeRelease = PendingCount();
            var releaseWatch = Stopwatch.StartNew();
            stageMouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, endPoint.X, endPoint.Y, 0)]);
            releaseWatch.Stop();
            // Let the sliced commit run the way the WinForms timer would drive it.
            var commitWatch = Stopwatch.StartNew();
            var advance = RequireMethod(typeof(MainForm), "AdvanceMinecraftBlockBrushCommit", []);
            var slices = 0;
            while (CommitPending())
            {
                var sliceWatch = Stopwatch.StartNew();
                advance.Invoke(form, []);
                sliceWatch.Stop();
                slices++;
                if (slices <= 3 || slices % 10 == 0)
                    Console.WriteLine($"[diag] slice{slices}_ms={sliceWatch.Elapsed.TotalMilliseconds:0.0}");
                if (slices > 4000) break;
                Application.DoEvents();
            }
            commitWatch.Stop();

            var highlightWatch = Stopwatch.StartNew();
            var runs = stage.GetBlockLayerHighlightRuns();
            highlightWatch.Stop();
            var occludedWatch = Stopwatch.StartNew();
            var occluded = stage.GetBlockLayerOccludedRuns();
            occludedWatch.Stop();

            Console.WriteLine($"[diag] move_ms avg={Average(handlerTimes):0.00} max={Max(handlerTimes):0.00} "
                + $"paint_ms avg={Average(paintTimes):0.00} max={Max(paintTimes):0.00} "
                + $"pending={pendingBeforeRelease} release_ms={releaseWatch.Elapsed.TotalMilliseconds:0.0} "
                + $"commit_ms={commitWatch.Elapsed.TotalMilliseconds:0.0} slices={slices} "
                + $"highlight_ms={highlightWatch.Elapsed.TotalMilliseconds:0.0} runs={runs.Count} "
                + $"occluded_ms={occludedWatch.Elapsed.TotalMilliseconds:0.0} occluded={occluded.Count}");
            var finalWatch = Stopwatch.StartNew();
            PaintStage(stage);
            finalWatch.Stop();
            Console.WriteLine($"[diag] final_paint_ms={finalWatch.Elapsed.TotalMilliseconds:0.0} "
                + $"tiles={stage.LastStats.TileDraws} drawn={stage.LastStats.DrawnObjects} "
                + $"tileBuilds={renderer.BlockTileCacheBuilds}");

            static double Average(List<double> values) => values.Count == 0 ? 0 : values.Average();
            static double Max(List<double> values) => values.Count == 0 ? 0 : values.Max();
            int PendingCount()
            {
                if (RequireField(typeof(MainForm), "_minecraftBlockBrush").GetValue(form) is not { } brush) return -1;
                var pending = brush.GetType().GetProperty("Pending")!.GetValue(brush)!;
                return (int)pending.GetType().GetProperty("Count")!.GetValue(pending)!;
            }
            bool CommitPending() =>
                RequireField(typeof(MainForm), "_minecraftBlockBrushCommit").GetValue(form) is not null;
        }
        finally
        {
            try { temporary.Delete(recursive: true); } catch { }
        }
    }
}
