using System.Diagnostics;
using System.Globalization;

namespace VectorAnimationEngine;

internal static class FlaInteraction
{
    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        var clock = Stopwatch.StartNew();
        var import = FlashProjectImport.Load(args[0], animationOnly: args[1] == "animation");
        var load = clock.Elapsed.TotalMilliseconds;
        try
        {
            var p = import.Project;
            var scene = p.Scenes.First();
            int n = scene.FrameCount;
            var canvas = scene.Canvas ?? new SceneCanvasSettings();
            Console.WriteLine($"diagnostics={import.Diagnostics.Count} first={import.Diagnostics.FirstOrDefault()}");
            Console.WriteLine($"{args[1]} import={load:F2}ms scenes={p.Scenes.Count} frames={n} fps={p.PlaybackFps} symbols={p.DrawingObjects.Count} instances={scene.Instances.Count} images={p.ImageAssets.Count} canvas={canvas.Width}x{canvas.Height}");
            var surface = new VectorScene();
            surface.CreateEmpty();
            using var stage = new StageControl(surface) { Size = new Size(canvas.Width, canvas.Height) };
            var assets = p.ImageAssets.ToDictionary(a => a.Id);
            stage.BitmapImageResolver = id => assets.TryGetValue(id, out var a)
                ? BitmapImageRasterizer.Decode(new FileInfo(a.SourcePath), a.ImportSettings, a) : null;
            stage.BitmapImageSamplingProvider = id => assets.GetValueOrDefault(id)?.ImportSettings.FilterMode == ImageFilterMode.Point
                ? BitmapSampling.Point : BitmapSampling.Linear;
            stage.SetCanvasPresentation(new SceneCanvasPresentation(canvas, null, SizeF.Empty, false, p.PlaybackFps, null, scene));
            using var csv = new StreamWriter(args[2]);
            csv.WriteLine("operation,frame,objects,composeMs,renderMs,totalMs");
            int busy = 0, peak = -1;
            void Run(string name, IEnumerable<int> frames, Action<int>? edit = null)
            {
                var times = new List<double>();
                foreach (int i in frames)
                {
                    int frame = i % n;
                    clock.Restart();
                    edit?.Invoke(i);
                    var composition = SceneCompositionBuilder.Build(surface, scene, p.DrawingObjects, frame, p.PlaybackFps);
                    stage.SetSceneCompositionResult(composition, requestPaint: false);
                    stage.SetSceneCompositionMaskClips(SceneCompositionMaskClip.Create(scene, frame, surface, composition));
                    stage.Frame = frame;
                    double build = clock.Elapsed.TotalMilliseconds;
                    using var image = stage.CaptureAnimationCanvas();
                    double total = clock.Elapsed.TotalMilliseconds;
                    times.Add(total);
                    if (name == "preview" && surface.ObjectCount > peak && scene.Instances.Any(x => x.EvaluateState(frame).Visible))
                    {
                        peak = surface.ObjectCount;
                        busy = frame;
                    }
                    csv.WriteLine($"{name},{frame},{surface.ObjectCount},{build:F3},{total-build:F3},{total:F3}");
                    if (times.Count == 1) image.Save(args[2]+name+".png", System.Drawing.Imaging.ImageFormat.Png);
                }
                csv.Flush();
                Console.WriteLine($"{name} samples={times.Count} first={times[0]:F2} avg={times.Average():F2} p95={times.Order().ElementAt((int)Math.Ceiling(times.Count*.95)-1):F2} max={times.Max():F2}");
            }
            Run("cold", [0]);
            Run("preview", Enumerable.Range(0, Math.Max(30, Math.Min(n,120))));
            var sweep = Enumerable.Range(0,30).Select(i => i*(n-1)/29).ToArray();
            Run("scrub", sweep.Concat(sweep.Reverse()));
            var random = new Random(42);
            Run("seek", Enumerable.Range(0,30).Select(_ => random.Next(n)));
            var target = scene.Instances.FirstOrDefault(x => x.EvaluateState(busy).Visible);
            if (target is null) throw new InvalidOperationException("No visible instance in sampled frames.");
            Console.WriteLine($"move frame={busy+1} objects={peak} target={target.Id}");
            Run("before", [busy]);
            var state = target.EvaluateState(busy);
            int step = 0;
            Run("move", Enumerable.Repeat(busy,30), _ => target.SetStateAtFrame(busy, state with { X = state.X + 4 * ++step }));
            Run("moved", [busy]);
            Run("restore", [busy], _ => target.SetStateAtFrame(busy, state));
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(import.TemporaryFiles); }
    }
}
