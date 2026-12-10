using System.Diagnostics;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunBlockChunkDragRegression()
    {
        var fixture = Environment.GetEnvironmentVariable("VECTOR_BENCH_BLOCK_CHUNK_DRAG_PROJECT");
        if (!string.IsNullOrWhiteSpace(fixture))
        {
            var (loaded, manifest) = ProjectPackageStore.OpenPackage(fixture);
            var scene = loaded.Scenes.First(scene => scene.BlockGrid is not null);
            if (scene.Instances.Count == 0) VerifyBlockChunkDrag(loaded, scene, manifest);
            else VerifyLayeredTerrainSymbolDrag(loaded, scene, manifest);
        }

        var directory = CreateTemporaryDirectory("block-chunk-drag");
        try
        {
            var path = Path.Combine(directory, "block.png");
            using (var image = new Bitmap(16, 16))
            {
                using var graphics = Graphics.FromImage(image);
                graphics.Clear(Color.Gray);
                graphics.FillRectangle(Brushes.OliveDrab, 0, 0, 16, 3);
                image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            var project = new VectorProject();
            var definition = project.Scenes[0];
            var scene = definition.DrawingScene;
            AssertTimeline(project.TryAddImageAssetFromSource("Block", path, BitmapImageRasterizer.ComputeSha256(path), 16, 16,
                VectorUnits.PixelsPerUnit, BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point },
                out var asset), "Could not add the chunk-drag texture.");
            const int columns = 25 * SceneBlockChunk.CellCount;
            const int rows = 4 * SceneBlockChunk.CellCount;
            var grid = new SceneBlockGrid(new SceneBlockGridSnapshot
            {
                Columns = columns, Rows = rows, CellPixels = 16, SectionDepth = 1,
                Layers = new() { [0] = scene.LayerIds[0] }, Palette = [new("block", asset!.Id, true)],
                Positions = Enumerable.Range(0, columns * rows).Select(index => (long)index).ToArray(),
                Materials = new int[columns * rows]
            });
            definition.BlockGrid = grid;
            using (scene.BeginBulkObjectAppend(columns * rows, [0]))
                for (var index = 0; index < columns * rows; index++)
                    scene.AddBitmapObject(0, grid.ArtworkCenter(grid.Decode(index)), new BitmapObjectData
                    {
                        ImageAssetId = asset.Id, BlockGridKey = index,
                        PlacedSize = new SizeF(grid.CellSize, grid.CellSize)
                    });
            VerifyBlockChunkDrag(project, definition, "", expectedChunks: 100);
        }
        finally { DeleteTemporaryDirectory(directory); }
    }

    private static void VerifyLayeredTerrainSymbolDrag(VectorProject project, SceneDefinition definition, string manifest)
    {
        const int sampleCount = 96;
        var source = definition.Instances.FirstOrDefault(instance =>
        {
            var artwork = project.DrawingObjects.FirstOrDefault(symbol => symbol.Id == instance.DrawingObjectId)?.Scene;
            return !instance.EditorHidden && instance.EvaluateState(0).Visible && artwork is { ObjectCount: > 0 }
                && Enumerable.Range(0, artwork.ObjectCount).All(index => artwork.TryGetBitmapObjectData(index, out var tile)
                    && tile.UsesAlignedTileEdges);
        }) ?? throw new InvalidOperationException("The block scene fixture has no visible tiled terrain symbol to duplicate.");
        var state = source.EvaluateState(0);
        var layer = definition.AddLayer(project, "Copied terrain");
        var position = new PointF(state.X + 720, state.Y + 180);
        AssertTimeline(project.TryAddSceneInstance(definition.Id, source.DrawingObjectId, position, state.Z, layer.Id,
            out var copy) && copy is not null, "Could not copy the terrain symbol onto its own layer.");
        copy!.SetStateAtFrame(0, state with { X = position.X, Y = position.Y });
        var instanceId = copy.Id;

        using var form = new MainForm
        {
            ClientSize = new Size(1760, 1000), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000)
        };
        ConfigureExperimental3DForRegression(form, enabled: false);
        form.Show();
        ((System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_timer").GetValue(form)!).Stop();
        RequireMethod(typeof(MainForm), "LoadProjectDocument").Invoke(form, [project, manifest]);
        ((WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        RequireMethod(typeof(MainForm), "SelectScenePreservingHistory").Invoke(form, [project.Scenes.ToList().IndexOf(definition)]);
        RequireMethod(typeof(MainForm), "EnsureSceneDrawingSurface").Invoke(form, []);
        RequireMethod(typeof(MainForm), "ChangeBlockSceneEditingMode").Invoke(form, [true]);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        timeline.AutoKeyframeEnabled = false;
        timeline.SelectSingleLayerTarget(layer.Id);
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Transform]);
        var select = RequireMethod(typeof(MainForm), "SetSceneInstanceSelection", [typeof(DrawingObjectInstanceDefinition), typeof(bool)]);
        var down = RequireMethod(typeof(MainForm), "StageMouseDown");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var up = RequireMethod(typeof(MainForm), "StageMouseUp");
        var flush = RequireMethod(typeof(MainForm), "ApplyPendingDrawingTransformPreview");
        var undo = RequireMethod(typeof(MainForm), "UndoLastEditCore");
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var allMet = true;
        foreach (var zoom in new[] { 1.12f, .48f, .1f })
        {
            var instance = definition.Instances.Single(candidate => candidate.Id == instanceId);
            select.Invoke(form, [instance, false]);
            RequireMethod(typeof(MainForm), "FlushDeferredPresentationOverlaysForPointerHitTest").Invoke(form, []);
            AssertTimeline(ReferenceEquals(stage.Scene, definition.DrawingScene) && stage.HasLayeredUnderlay
                && stage.TransformBoundsVisible && stage.DrawingObjectSelectionVisible,
                "The copied terrain symbol must have an editable 2D transform box above the native terrain.");
            var bounds = stage.TransformBounds;
            stage.RestoreViewState(stage.CaptureViewState() with
            {
                Zoom = zoom,
                CameraX = bounds.Left + bounds.Width / 2,
                CameraY = bounds.Top + bounds.Height / 2
            });
            PaintStage(stage);
            var uploads = renderer.BlockTileBitmapUploads;
            var geometryRevision = stage.Scene.GeometryRevision;
            var start = Point.Round(stage.WorldToScreen(bounds.Left + bounds.Width * .37f, bounds.Top + bounds.Height * .28f));
            down.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
            var samples = new double[sampleCount];
            var end = start;
            for (var frame = -10; frame < sampleCount; frame++)
            {
                var phase = frame + 10;
                end = new Point(start.X + 9 + phase % 22, start.Y + 10 + phase % 13);
                var started = Stopwatch.GetTimestamp();
                move.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0)]);
                flush.Invoke(form, []);
                PaintStage(stage);
                var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                AssertTimeline(stage.LastFrameUsedDirect2D && renderer.DrewBlockTilesThisFrame
                    && stage.Scene.GeometryRevision == geometryRevision && renderer.BlockTileBitmapUploads == uploads,
                    "Moving the copied symbol must render with the retained native terrain on Direct2D.");
                if (frame >= 0) samples[frame] = elapsed;
            }
            up.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0)]);
            AssertTimeline(instance.EvaluatePosition(0) != position
                && definition.Instances.Single(candidate => candidate.Id == source.Id).EvaluatePosition(0) == state.Position,
                "Moving the copy must leave the source instance in place.");
            AssertTimeline(undo.Invoke(form, []) is true
                && definition.Instances.Single(candidate => candidate.Id == instanceId).EvaluatePosition(0) == position,
                "One undo must restore the terrain copy to its initial position.");

            Array.Sort(samples);
            var p95 = samples[(int)Math.Ceiling(sampleCount * .95) - 1];
            allMet &= samples[^1] <= 1000d / 90;
            Console.WriteLine(FormattableString.Invariant($"layered_terrain_symbol_drag zoom={zoom} viewport={stage.Width}x{stage.Height} frames={sampleCount} avg_ms={samples.Average():0.###} p95_ms={p95:0.###} max_ms={samples[^1]:0.###}"));
        }
        Console.WriteLine($"layered_terrain_symbol_drag_90fps_budget_met={allMet.ToString().ToLowerInvariant()}");

        select.Invoke(form, [definition.Instances.Single(candidate => candidate.Id == instanceId), false]);
        RequireMethod(typeof(MainForm), "FlushDeferredPresentationOverlaysForPointerHitTest").Invoke(form, []);
        AssertTimeline(stage.TransformBoundsVisible && stage.HasLayeredUnderlay,
            "The navigation fixture must display the copied terrain above the native terrain.");
        VerifyLayeredTerrainNavigation(stage);
    }

    private static void VerifyLayeredTerrainNavigation(StageControl stage)
    {
        const int halfSweep = 24;
        var bounds = stage.TransformBounds;
        var centered = stage.CaptureViewState() with
        {
            CameraX = bounds.Left + bounds.Width / 2,
            CameraY = bounds.Top + bounds.Height / 2
        };
        var endPreview = RequireMethod(typeof(StageControl), "EndZoomLodPreview", [typeof(bool)]);
        var anchor = new Point(stage.Width / 2 + 20, stage.Height / 2 - 10);
        var allMet = true;
        foreach (var zoom in new[] { .02f, .1f, .48f, 1.12f, 3.7f })
        {
            var label = FormattableString.Invariant($"layered_terrain_symbol_{zoom}_{stage.Width}x{stage.Height}");
            stage.RestoreViewState(centered with { Zoom = zoom });
            PaintStage(stage);
            allMet &= Measure("pan", frame =>
            {
                var direction = SweepDirection(frame);
                stage.Pan(2 * direction, direction);
            });

            endPreview.Invoke(stage, [false]);
            stage.RestoreViewState(centered with { Zoom = zoom });
            PaintStage(stage);
            allMet &= Measure("zoom", frame => stage.ZoomAt(anchor,
                SweepDirection(frame) > 0 ? 1.0125f : 1f / 1.0125f, interactivePreview: true));
            endPreview.Invoke(stage, [true]);

            bool Measure(string action, Action<int> update)
            {
                var met = MeasureNavigation130(stage, label, action, frame =>
                {
                    VerifyFrame();
                    update(frame);
                });
                VerifyFrame();
                return met;
            }
        }
        Console.WriteLine($"layered_terrain_symbol_navigation_130fps_budget_met={allMet.ToString().ToLowerInvariant()}");

        static int SweepDirection(int frame) => frame % (halfSweep * 2) < halfSweep ? 1 : -1;

        void VerifyFrame() => AssertTimeline(stage.LastFrameUsedDirect2D && stage.HasLayeredUnderlay,
            "Navigating the copied terrain must keep the layered scene on Direct2D.");
    }

    private static void VerifyBlockChunkDrag(VectorProject project, SceneDefinition definition, string manifest,
        int? expectedChunks = null)
    {
        using var form = new MainForm
        {
            ClientSize = new Size(2460, 1320), ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Location = Point.Empty
        };
        ConfigureExperimental3DForRegression(form, enabled: false);
        form.Show();
        ((System.Windows.Forms.Timer)RequireField(typeof(MainForm), "_timer").GetValue(form)!).Stop();
        RequireMethod(typeof(MainForm), "LoadProjectDocument").Invoke(form, [project, manifest]);
        ((WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!).SelectedView = WorkspaceView.SceneEditor;
        RequireMethod(typeof(MainForm), "SelectScenePreservingHistory").Invoke(form, [project.Scenes.ToList().IndexOf(definition)]);
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        timeline.AutoKeyframeEnabled = false;
        RequireMethod(typeof(MainForm), "ChangeBlockSceneEditingMode").Invoke(form, [true]);
        var scene = definition.DrawingScene;
        var selectAll = RequireMethod(typeof(MainForm), "SelectAllObjectsInCurrentFrame");
        var activate = RequireMethod(typeof(MainForm), "ActivateTool");
        activate.Invoke(form, [ToolMode.Transform]);
        selectAll.Invoke(form, []);
        AssertTimeline(ReferenceEquals(stage.Scene, scene) && stage.UsesOnlyBlockChunkBoxes && stage.TransformBoundsVisible,
            "The chunk-drag fixture must use the editable 2D transform box.");
        var chunks = stage.BlockChunkSelectionBoxes().ToArray();
        AssertTimeline(chunks.Length > 0 && (!expectedChunks.HasValue || chunks.Length == expectedChunks.Value),
            $"Expected {expectedChunks} selected chunks, got {chunks.Length}.");
        var bounds = chunks.Aggregate(RectangleF.Union);
        stage.RestoreViewState(stage.CaptureViewState() with
        {
            CameraX = bounds.Left + bounds.Width / 2,
            CameraY = bounds.Top + bounds.Height / 2,
            Zoom = Math.Min(stage.Width / bounds.Width, stage.Height / bounds.Height) * VectorUnits.UnitsPerPixel * .8f
        });
        Application.DoEvents();
        PaintStage(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var objects = stage.SelectedObjects.ToArray();
        var before = objects.Select(index => new PointF(scene.X[index], scene.Y[index])).ToArray();
        var start = Point.Round(stage.WorldToScreen(bounds.Left + bounds.Width / 3, bounds.Top + bounds.Height / 2));
        var down = RequireMethod(typeof(MainForm), "StageMouseDown");
        var move = RequireMethod(typeof(MainForm), "StageMouseMove");
        var up = RequireMethod(typeof(MainForm), "StageMouseUp");
        var flush = RequireMethod(typeof(MainForm), "FlushLineDragPreview");
        var samples = new List<double>(360);
        var uploads = renderer.BlockTileBitmapUploads;
        var offset = PointF.Empty;
        AssertTimeline(stage.GpuAccelerationActive && renderer.DrewBlockTilesThisFrame,
            "The chunk-drag fixture must use hardware Direct2D with a warm terrain cache.");
        for (var drag = 0; drag < 3; drag++)
        {
            var baseline = scene.GeometryRevision;
            down.Invoke(form, [stage, Pointer(start, 1)]);
            var end = start;
            for (var frame = -8; frame < 120; frame++)
            {
                end = new Point(start.X + 8 + (frame + 8) % 40, start.Y + 9 + (frame + 8) % 17);
                var previousFrame = stage.RenderedFrameCount;
                var started = Stopwatch.GetTimestamp();
                move.Invoke(form, [stage, Pointer(end)]);
                flush.Invoke(form, []);
                if (stage.RenderedFrameCount == previousFrame) PaintStage(stage);
                var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (frame >= 0) samples.Add(elapsed);
                AssertTimeline(stage.BlockChunkDragActive && stage.LastFrameUsedDirect2D && renderer.DrewBlockTilesThisFrame
                    && scene.GeometryRevision == baseline && renderer.BlockTileBitmapUploads == uploads,
                    "Chunk dragging must present retained terrain without mutating geometry or uploading textures each frame.");
            }
            var delta = stage.BlockChunkDragOffset;
            offset = new PointF(offset.X + delta.X, offset.Y + delta.Y);
            var released = Stopwatch.GetTimestamp();
            up.Invoke(form, [stage, Pointer(end, 1)]);
            PaintStage(stage);
            Console.WriteLine(FormattableString.Invariant($"block_chunk_drag_release_ms={Stopwatch.GetElapsedTime(released).TotalMilliseconds:0.###}"));
            AssertTimeline(!stage.BlockChunkDragActive && objects.Select((index, i) =>
                scene.X[index] == before[i].X + offset.X && scene.Y[index] == before[i].Y + offset.Y).All(match => match),
                "Releasing the chunk drag must commit the same offset that was presented.");
            uploads = renderer.BlockTileBitmapUploads;
            start = end;
        }
        for (var drag = 0; drag < 3; drag++)
            AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEditCore").Invoke(form, []) is true,
                "Each chunk drag must be one undoable operation.");
        AssertTimeline(objects.Select((index, i) => new PointF(scene.X[index], scene.Y[index]) == before[i]).All(match => match),
            "Undo must restore all the original chunk positions.");

        activate.Invoke(form, [ToolMode.ObjectSelect]);
        selectAll.Invoke(form, []);
        var seed = objects[objects.Length / 2];
        var arrowStart = Point.Round(stage.WorldToScreen(scene.X[seed], scene.Y[seed]));
        var arrowEnd = new Point(arrowStart.X + 32, arrowStart.Y + 12);
        down.Invoke(form, [stage, Pointer(arrowStart, 1)]);
        move.Invoke(form, [stage, Pointer(arrowEnd)]);
        flush.Invoke(form, []);
        AssertTimeline(stage.BlockChunkDragActive && !stage.BlockChunkDragOffset.IsEmpty,
            "The selection arrow must also preview the selected chunks as a group.");
        up.Invoke(form, [stage, Pointer(arrowStart, 1)]);
        AssertTimeline(!stage.BlockChunkDragActive && objects.Select((index, i) =>
            new PointF(scene.X[index], scene.Y[index]) == before[i]).All(match => match),
            "Returning the pointer to its start before release must clear the offset.");

        samples.Sort();
        var p95 = samples[(int)Math.Ceiling(samples.Count * .95) - 1];
        var max = samples[^1];
        Console.WriteLine(FormattableString.Invariant($"block_chunk_drag chunks={chunks.Length} tiles={objects.Length} viewport={stage.Width}x{stage.Height} dpi={stage.DeviceDpi} hardware={stage.GpuAccelerationActive} frames={samples.Count} avg_ms={samples.Average():0.###} p95_ms={p95:0.###} max_ms={max:0.###}"));
        Console.WriteLine($"block_chunk_drag_90fps_budget_met={(max <= 1000d / 90).ToString().ToLowerInvariant()}");

        static MouseEventArgs Pointer(Point point, int clicks = 0) => new(MouseButtons.Left, clicks, point.X, point.Y, 0);
    }
}
