using System.Collections;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

// One process per source. Load the editor and its own dependencies (including
// its JSON runtime) separately so the probe can also exercise earlier builds.
internal static class Program
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly Size Viewport = new(1070, 501);

    private sealed class EditorContext(string directory) : AssemblyLoadContext
    {
        protected override Assembly? Load(AssemblyName name)
        {
            var file = Path.Combine(directory, name.Name + ".dll");
            return File.Exists(file) ? LoadFromAssemblyPath(file) : null;
        }
    }

    private sealed class Report(string file)
    {
        public string File { get; } = file;
        public bool Ok { get; set; }
        public string Stage { get; set; } = "setup";
        public string? Error { get; set; }
        public double ImportMs { get; set; }
        public double WorkbenchMs { get; set; }
        public double OpenMs { get; set; }
        public double TotalMs { get; set; }
        public long PeakBytes { get; set; }
        public int Scenes { get; set; }
        public int Symbols { get; set; }
        public int Instances { get; set; }
        public int Images { get; set; }
        public int Frames { get; set; }
        public float CanvasWidth { get; set; }
        public float CanvasHeight { get; set; }
        public int Diagnostics { get; set; }
        public string? MeshFailure { get; set; }
        public int PlacementsWithKeys { get; set; }
        public long PlacementStates { get; set; }
        public Dictionary<string, int> LayerModes { get; } = [];
        public int FilteredLayers { get; set; }
        public Dictionary<string, double> ImportTraceMs { get; } = [];
        public Dictionary<string, double> FirstPanTraceMs { get; } = [];
        public Dictionary<string, double> FirstZoomTraceMs { get; } = [];
        public Dictionary<string, double> RepeatSeekTraceMs { get; } = [];
        public List<string?> BaseFrameHashes { get; } = [];
        public int VerifiedRestores { get; set; }
        public Dictionary<string, int> HostShapes { get; } = [];
        public Dictionary<string, int> UnderlayShapes { get; } = [];
        public Dictionary<string, int> DiagnosticCodes { get; } = [];
        public Sample? Initial { get; set; }
        public List<Sample> Samples { get; } = [];
    }

    private sealed record Sample(string Operation, int Round, int Index, int TargetFrame, int Frame,
        double InputMs, double StageMs, double TotalMs, long Presents, int Width, int Height,
        float Zoom, float CameraX, float CameraY, int HostObjects, int UnderlayObjects,
        int Visible, int Drawn, bool D2d, bool Gpu, string Path, long Uploads, long FrameHits,
        bool Projected, int GdiBuilds, int GdiReuses, int Overscan, long WorkspaceRevision,
        long PlanEpoch, string? Surface, bool CompositionReused, int CachedCompositions,
        long HostAtoms, long UnderlayAtoms, long MeshVertices);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 3 || !Path.GetExtension(args[2]).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Usage: CorpusProbe <editor directory> <file.fla> <new result.json>");
            return 2;
        }
        var result = Path.GetFullPath(args[2]);
        var report = new Report(Path.GetFullPath(args[1]));
        var total = Stopwatch.StartNew();
        DirectoryInfo? scratch = null;
        try
        {
            if (!Path.GetExtension(report.File).Equals(".fla", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expected a .fla source.");
            using var source = File.Open(report.File, FileMode.Open, FileAccess.Read, FileShare.Read);
            scratch = Directory.CreateTempSubdirectory("v2d-fla-probe-");
            var settings = Path.Combine(scratch.FullName, "settings.json");
            // A missing settings file would load the real user's settings.
            File.WriteAllText(settings, "{}");
            Environment.SetEnvironmentVariable("V2D_APPLICATION_SETTINGS_PATH", settings);
            Environment.SetEnvironmentVariable("V2D_LOG_DIR", scratch.FullName);
            Environment.SetEnvironmentVariable("TEMP", scratch.FullName);
            Environment.SetEnvironmentVariable("TMP", scratch.FullName);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);

            var directory = Path.GetFullPath(args[0]);
            AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", directory + Path.DirectorySeparatorChar);
            var engine = new EditorContext(directory).LoadFromAssemblyPath(Path.Combine(directory, "VectorAnimationEngine.dll"));
            Run(engine, report);
            report.Stage = "done";
            report.Ok = true;
        }
        catch (Exception ex)
        {
            // Reflection wraps the importer's own diagnostic. Unwrap only
            // reflection, retaining the converter's exit code and stderr.
            while (ex is TargetInvocationException { InnerException: { } inner }) ex = inner;
            report.Error = ex.ToString();
        }
        finally
        {
            try { scratch?.Delete(recursive: true); }
            catch (Exception ex)
            {
                if (report.Ok) report.Stage = "cleanup";
                report.Ok = false;
                report.Error += "Failed to clean up " + scratch?.FullName + " " + ex.Message;
            }
        }
        report.TotalMs = total.Elapsed.TotalMilliseconds;
        using var process = Process.GetCurrentProcess();
        report.PeakBytes = process.PeakWorkingSet64;
        Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        using var output = File.Open(result, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, report, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        return report.Ok ? 0 : 1;
    }

    private static T Read<T>(object target, string name)
    {
        var type = target.GetType();
        var property = type.GetProperty(name, Instance);
        if (property is not null) return (T)property.GetValue(target)!;
        var field = type.GetField(name, Instance) ?? throw new MissingMemberException(type.Name, name);
        return (T)field.GetValue(target)!;
    }

    // Diagnostic runs only. Read the actual premultiplied software base after
    // presentation, excluding cursors, selections and other animated overlays.
    private static string? HashBase(Bitmap? image)
    {
        if (image is null) return null;
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly,
            PixelFormat.Format32bppPArgb);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var row = new byte[checked(image.Width * 4)];
            for (int y = 0; y < image.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                hash.AppendData(row);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally { image.UnlockBits(data); }
    }

    private static void RecordTrace(object node, string prefix, Dictionary<string, double> destination)
    {
        string name = prefix + Read<string>(node, "Name");
        destination[name] = Read<double>(node, "Milliseconds");
        foreach (object child in Read<IEnumerable>(node, "Children")) RecordTrace(child, name + "/", destination);
    }

    private static void Run(Assembly engine, Report report)
    {
        Type EditorType(string name) => engine.GetType("VectorAnimationEngine." + name, throwOnError: true)!;
        EditorType("Benchmark").GetProperty("IsRunning", Static)!.SetValue(null, true);
        object? imported = null;
        try
        {
            report.Stage = "import";
            var load = EditorType("FlashProjectImport").GetMethod("Load", Static)!;
            var trace = Environment.GetEnvironmentVariable("V2D_FLA_TRACE") == "1"
                ? Activator.CreateInstance(EditorType("NavigationTrace"), Instance, null, ["import"], null) : null;
            var scope = trace is null ? null : (IDisposable)trace.GetType().GetMethod("Begin", Instance)!.Invoke(trace, null)!;
            var watch = Stopwatch.StartNew();
            try { imported = load.Invoke(null, [report.File, null, false])!; }
            finally
            {
                report.ImportMs = watch.Elapsed.TotalMilliseconds;
                scope?.Dispose();
                if (trace is not null) RecordTrace(trace, "", report.ImportTraceMs);
            }

            var project = Read<object>(imported, "Project");
            var scenes = Read<IEnumerable>(project, "Scenes").Cast<object>().ToArray();
            var symbols = Read<IEnumerable>(project, "DrawingObjects").Cast<object>().ToArray();
            report.Scenes = scenes.Length;
            report.Symbols = symbols.Length;
            foreach (var owner in scenes.Concat(symbols))
            foreach (object placement in Read<IEnumerable>(owner, "Instances"))
            {
                var keys = Read<IEnumerable>(placement, "StateKeyframes").Cast<object>().Count();
                report.Instances++;
                if (keys != 0) report.PlacementsWithKeys++;
                report.PlacementStates += 1L + keys;
            }
            report.Images = Read<IEnumerable>(project, "ImageAssets").Cast<object>().Count();
            report.CanvasWidth = Read<float>(imported, "Width");
            report.CanvasHeight = Read<float>(imported, "Height");
            report.Frames = Read<int>(imported, "FrameCount");
            foreach (object diagnostic in Read<IEnumerable>(imported, "Diagnostics"))
            {
                var code = Read<string>(diagnostic, "Code");
                report.DiagnosticCodes[code] = report.DiagnosticCodes.GetValueOrDefault(code) + 1;
                report.Diagnostics++;
            }

            report.Stage = "workbench";
            watch.Restart();
            using var main = (Form)Activator.CreateInstance(EditorType("MainForm"))!;
            main.ShowInTaskbar = false;
            main.StartPosition = FormStartPosition.Manual;
            main.Bounds = new Rectangle(-30000, -30000, 1480, 920);
            const int extendedStyle = -20, noActivate = 0x08000000;
            SetWindowLongW(main.Handle, extendedStyle, GetWindowLongW(main.Handle, extendedStyle) | noActivate);
            main.Show();
            Application.DoEvents();
            report.WorkbenchMs = watch.Elapsed.TotalMilliseconds;
            Measure(main, imported, report);
            report.Stage = "cleanup";
        }
        finally
        {
            try
            {
                if (imported is not null)
                    EditorType("FlashDocumentImporter").GetMethod("DeleteTemporaryImages", Static)!
                        .Invoke(null, [Read<object?>(imported, "TemporaryFiles")]);
            }
            finally { EditorType("ProjectTemporaryResources").GetMethod("Cleanup", Static)!.Invoke(null, null); }
        }
    }

    private static void Measure(Form main, object imported, Report report)
    {
        var stage = Read<Control>(main, "_stage");
        var timeline = Read<Control>(main, "_timeline");
        var renderer = Read<object>(stage, "_direct2DRenderer");
        var stageType = stage.GetType();
        var count = stageType.GetProperty("RenderedFrameCount", Instance)!.GetMethod!.CreateDelegate<Func<long>>(stage);
        var flush = stageType.GetMethod("Update", Instance | BindingFlags.DeclaredOnly)!.CreateDelegate<Action>(stage);
        var pan = stageType.GetMethod("Pan", Instance)!.CreateDelegate<Action<float, float>>(stage);
        var zoom = stageType.GetMethod("ZoomAt", Instance)!.CreateDelegate<Action<Point, float, bool>>(stage);
        var panProjected = stageType.GetMethod("PanReferenceCamera", Instance)!.CreateDelegate<Action<float, float>>(stage);
        var zoomProjected = stageType.GetMethod("ZoomReferenceCamera", Instance)!.CreateDelegate<Action<float>>(stage);
        var seek = timeline.GetType().GetProperty("CurrentFrame", Instance)!.SetMethod!.CreateDelegate<Action<int>>(timeline);
        var open = main.GetType().GetMethod("OpenImportedFlashProject", Instance)!;
        var clock = new Stopwatch();
        bool hashBase = Environment.GetEnvironmentVariable("V2D_FLA_HASH_BASE") == "1";
        var singleWorker = stageType.Assembly.GetType("VectorAnimationEngine.ParallelBatch")!.GetMethod("PushWorkerLimit", Static)!;
        var traceType = Environment.GetEnvironmentVariable("V2D_FLA_TRACE") == "1"
            ? stageType.Assembly.GetType("VectorAnimationEngine.NavigationTrace", true) : null;

        void SampleAction(string operation, int round, int index, int target, Action action)
        {
            report.Stage = operation;
            var uploads = Read<long>(renderer, "MeshUploads");
            var hits = Read<long>(renderer, "DrawingFrameHits");
            var before = count();
            var destination = (operation, round, index) switch
            {
                ("pan", 1, 0) => report.FirstPanTraceMs,
                ("zoom", 1, 0) => report.FirstZoomTraceMs,
                ("seek", 2, 0) => report.RepeatSeekTraceMs,
                _ => null
            };
            var trace = traceType is not null && destination is not null
                ? Activator.CreateInstance(traceType, Instance, null, [operation], null) : null;
            var scope = trace is null ? null : (IDisposable)traceType!.GetMethod("Begin", Instance)!.Invoke(trace, null)!;
            clock.Restart();
            action();
            var inputMs = clock.Elapsed.TotalMilliseconds;
            if (count() == before) flush();
            var stageMs = clock.Elapsed.TotalMilliseconds;
            timeline.Update();
            var totalMs = clock.Elapsed.TotalMilliseconds;
            if (trace is not null)
            {
                scope!.Dispose();
                RecordTrace(trace, "", destination!);
            }

            var stats = Read<object>(stage, "LastStats");
            var underlay = Read<object?>(stage, "UnderlayScene");
            var direct = Read<bool>(stage, "LastFrameUsedDirect2D");
            bool projected = Read<bool>(stage, "RendersReferenceProjection");
            if (hashBase)
                report.BaseFrameHashes.Add(direct ? null : HashBase(Read<Bitmap?>(stage, "_gdiBaseFrameBitmap")));
            var compositor = Read<object?>(stage, "_layerBlendCompositor");
            var sample = new Sample(operation, round, index, target, Read<int>(stage, "Frame"),
                inputMs, stageMs, totalMs, count() - before, stage.Width, stage.Height,
                Read<float>(stage, "ActiveViewZoom"), Read<float>(stage, projected ? "ReferenceTargetX" : "CameraX"),
                Read<float>(stage, projected ? "ReferenceTargetY" : "CameraY"),
                Read<int>(Read<object>(stage, "Scene"), "ObjectCount"), underlay is null ? 0 : Read<int>(underlay, "ObjectCount"),
                Read<int>(stats, "VisibleObjects"), Read<int>(stats, "DrawnObjects"), direct, Read<bool>(stage, "GpuAccelerationActive"),
                direct ? Read<string>(stage, "LastDirect2DSceneDrawPath") : "gdi",
                Read<long>(renderer, "MeshUploads") - uploads, Read<long>(renderer, "DrawingFrameHits") - hits,
                projected, Read<int>(stage, "LastGdiBaseFrameCacheBuilds"),
                Read<int>(stage, "LastGdiBaseFrameCacheReuses"), Read<int>(stage, "_gdiBaseFrameOverscan"),
                Read<long>(stage, "Reference3DWorkspaceFrameCacheRevision"), Read<long>(stage, "_reference3DRenderPlanEpoch"),
                compositor is null ? null : Read<Size>(compositor, "SurfaceSize").ToString(),
                Read<bool>(main, "_lastSceneCompositionReused"), Read<ICollection>(main, "_sceneFrameCompositions").Count,
                Read<long>(Read<object>(stage, "Scene"), "VirtualAtomCount"),
                underlay is null ? 0 : Read<long>(underlay, "VirtualAtomCount"),
                Convert.ToInt64(Read<object>(renderer, "MeshVertices")));
            var previous = report.Samples.Count > 0 ? report.Samples[^1] : report.Initial;
            if (operation == "open")
            {
                report.Initial = sample;
                report.OpenMs = totalMs;
                report.MeshFailure = Read<string?>(renderer, "MeshFailure");
                foreach (var scene in new[] { Read<object>(stage, "Scene"), underlay })
                {
                    if (scene is null) continue;
                    var modes = Read<Array>(scene, "LayerBlendModes");
                    int layerCount = Read<int>(scene, "LayerCount");
                    for (int i = 0; i < layerCount; i++)
                    {
                        var mode = modes.GetValue(i)!.ToString()!;
                        report.LayerModes[mode] = report.LayerModes.GetValueOrDefault(mode) + 1;
                    }
                    report.FilteredLayers += Read<IDictionary>(scene, "_layerSymbolFilters").Count;
                    var shapes = scene == underlay ? report.UnderlayShapes : report.HostShapes;
                    var kinds = Read<Array>(scene, "ShapeKind");
                    int objectCount = Read<int>(scene, "ObjectCount");
                    for (int i = 0; i < objectCount; i++)
                    {
                        var kind = kinds.GetValue(i)!.ToString()!;
                        shapes[kind] = shapes.GetValueOrDefault(kind) + 1;
                    }
                }
            }
            else report.Samples.Add(sample);
            if (hashBase && !direct && sample.GdiReuses > 0
                && (sample.Projected || sample.CameraX == Read<float>(stage, "_gdiBaseFrameCameraX")
                    && sample.CameraY == Read<float>(stage, "_gdiBaseFrameCameraY")))
            {
                using var limit = (IDisposable)singleWorker.Invoke(null, [1])!;
                using var baseline = new Bitmap(stage.Width + 2 * sample.Overscan, stage.Height + 2 * sample.Overscan,
                    PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(baseline))
                {
                    if (sample.Overscan > 0) g.TranslateTransform(sample.Overscan, sample.Overscan);
                    if (sample.Projected) stageType.GetMethod("DrawGdiReferenceBase", Instance)!.Invoke(stage, [g]);
                    else stageType.GetMethod("DrawGdiBase2D", Instance)!.Invoke(stage, [g, false]);
                }
                if (HashBase(baseline) != report.BaseFrameHashes[^1])
                    throw new InvalidOperationException($"Software base differs from serial redraw at {operation} {target}.");
                report.VerifiedRestores++;
            }
            if (sample.Presents < 1 || Read<bool>(stage, "_paintFailureLogged"))
                throw new InvalidOperationException($"Stage did not present {operation} frame {target}.");
            if (sample.Frame != target || Read<int>(timeline, "CurrentFrame") != target)
                throw new InvalidOperationException($"Failed to display requested frame {target}.");
            if (previous is not null && ((operation == "pan" && sample.CameraX == previous.CameraX
                && sample.CameraY == previous.CameraY) || (operation == "zoom" && sample.Zoom == previous.Zoom)))
                throw new InvalidOperationException($"Active camera did not respond to {operation}.");
            if (stage.ClientSize != Viewport)
                throw new InvalidOperationException($"Unexpected viewport {stage.ClientSize}.");
        }

        SampleAction("open", 0, 0, 0, () =>
        {
            open.Invoke(main, [imported, report.File]);
            if (stage.ClientSize != Viewport) main.Size += Viewport - stage.ClientSize;
            Application.DoEvents();
        });
        report.Frames = Read<int>(Read<object>(timeline, "Context"), "FrameCount");
        if (report.Frames < 1) throw new InvalidDataException("Imported timeline has no frames.");
        if (report.Frames > 1)
        {
            // Open already displayed frame zero. Visit the other evenly spaced
            // frames first, then return to zero so every step changes frame.
            int points = Math.Min(5, report.Frames);
            for (int round = 1; round <= 2; round++)
            for (int i = 0; i < points; i++)
            {
                int target = (i + 1) % points * (report.Frames - 1) / (points - 1);
                SampleAction("seek", round, i, target, () => seek(target));
            }
        }

        bool reference = Read<bool>(stage, "RendersReferenceProjection");
        var move = reference ? panProjected : pan;
        for (int round = 1; round <= 2; round++)
        {
            SampleAction("pan", round, 0, 0, () => move(16, 9));
            SampleAction("pan", round, 1, 0, () => move(-16, -9));
        }
        var center = new Point(stage.Width / 2, stage.Height / 2);
        float Scale() => Read<float>(stage, reference ? "ReferenceZoomScale" : "Zoom");
        void ChangeZoom(float factor)
        {
            if (reference) zoomProjected(factor);
            else zoom(center, factor, false);
        }
        var originalZoom = Scale();
        var maxZoom = (float)stageType.GetField(reference ? "MaximumReferenceZoom" : "MaximumZoom", Static)!.GetRawConstantValue()!;
        float step = originalZoom * 1.25f <= maxZoom ? 1.25f : .8f;
        for (int round = 1; round <= 2; round++)
        {
            SampleAction("zoom", round, 0, 0, () => ChangeZoom(step));
            var back = originalZoom / Scale();
            SampleAction("zoom", round, 1, 0, () => ChangeZoom(back));
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowLongW(nint window, int index, int value);
}
