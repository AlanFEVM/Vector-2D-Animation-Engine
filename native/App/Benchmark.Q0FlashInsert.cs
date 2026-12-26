namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void AssertQ0FlashInsert(string root, string fla)
    {
        foreach (var animation in new[] { false, true })
        {
            var result = MainForm.LoadFlashImportSource(fla, animationOnly: animation);
            AssertTimeline(result.Fps == 24 && result.Diagnostics.Any(note => note.Code == "q0fla-warning")
                && result.Width == 160 && result.Height == 120 && result.FrameCount == 4,
                "Insert did not use q0fla's integer clock and conversion report.");
            Check(result.Project);
            var path = MainForm.SaveImportedFlashProject(result, Path.Combine(root, "Rust" + animation));
            Check(ProjectVaultStore.Load(path));
        }

        var damaged = Path.Combine(root, "损坏的动画.FLA");
        File.WriteAllBytes(damaged, FlashOleFixture());
        ExpectInvalidData(() => MainForm.LoadFlashImportSource(damaged), "q0fla accepted a truncated OLE container.");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try
        {
            MainForm.LoadFlashImportSource(fla, new CancelFlashPathImport(stop));
            throw new InvalidOperationException("Canceled q0fla import opened a document.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }

        static void Check(VectorProject project)
        {
            var scene = project.Scenes.Single();
            var leaf = project.DrawingObjects.Single(s => s.Name == "Leaf");
            var track = scene.Timeline.FindTrackByTargetId(scene.Layers.Single(l => l.Name == "Animated").Id)!;
            AssertTimeline(leaf.Scene.ObjectCount > 0 && leaf.Scene.ShapeKind[0] == ShapeKind.Path
                && track.EvaluateExposure(1).SourceKeyframeFrame == 0 && !track.EvaluateExposure(2).HasContent
                && scene.Instances.Count(i => i.DrawingObjectId == leaf.Id) == 2,
                "q0fla lost editable paths, shared symbols or held and blank exposures.");
            var destination = new VectorScene();
            for (var frame = 0; frame < 4; frame++)
            {
                SceneCompositionBuilder.Build(destination, scene, project.DrawingObjects, frame, project.PlaybackFps);
                AssertTimeline(destination.ObjectCount == (frame == 2 ? 0 : 1), "q0fla visibility mismatch.");
                if (frame == 2) continue;
                AssertFlashBounds(destination, 0, frame == 3
                    ? new RectangleF(-50, 20, 30, 20) : new RectangleF(-60, -30, 10, 10));
                AssertFlashFramePixel(destination, Color.Red);
            }
        }
    }
}
