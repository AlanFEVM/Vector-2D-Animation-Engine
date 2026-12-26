using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private sealed record Q0Playback(int[] Frames);

    internal static FlashDocumentImportResult LoadQ0Fla(string path, IProgress<FlashParseProgress>? progress)
    {
        var token = (progress as ICancelableFlashProgress)?.Cancellation ?? default;
        token.ThrowIfCancellationRequested();
        var exe = Path.Combine(AppContext.BaseDirectory, "Tools", "q0fla", "v2d-q0fla.exe");
        if (!File.Exists(exe))
            throw new FileNotFoundException(AnimationMessage("The q0fla importer is missing.", "未找到 q0fla 导入器。"), exe);
        progress?.Report(new("Reading Flash document", Item: "q0fla"));
        using var process = Process.Start(new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe)!, ArgumentList = { Path.GetFullPath(path) }
        }) ?? throw new IOException("q0fla");
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception error) { AppLog.Error("q0fla", error); }
        }
        using var cancel = token.Register(Stop);
        var errors = process.StandardError.ReadToEndAsync();
        var commands = new VectorProject.ImportSession();
        var files = new List<string>();
        try
        {
            using var input = new BinaryReader(process.StandardOutput.BaseStream);
            var reader = new Q0Reader(input, commands, files, progress, token);
            try
            {
                reader.Read();
                if (input.BaseStream.ReadByte() != -1) throw new InvalidDataException("Unexpected q0fla data.");
            }
            catch (EndOfStreamException error)
            {
                process.WaitForExit();
                throw new InvalidDataException($"q0fla ({process.ExitCode}) {errors.GetAwaiter().GetResult().Trim()}", error);
            }
            process.WaitForExit();
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new InvalidDataException(errors.GetAwaiter().GetResult());
            return reader.Build(Path.GetFileNameWithoutExtension(path));
        }
        catch
        {
            Stop();
            DeleteTemporaryImages(files);
            ProjectTemporaryResources.DiscardUnopenedImport(commands.ProjectId);
            token.ThrowIfCancellationRequested();
            throw;
        }
    }

    private sealed partial class Q0Reader(BinaryReader input, VectorProject.ImportSession commands, List<string> files,
        IProgress<FlashParseProgress>? progress, CancellationToken token)
    {
        private readonly Dictionary<string, DrawingObjectDefinition> _assets = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TimelineSpec> _library = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DrawingObjectDefinition> _symbols = new(StringComparer.Ordinal);
        private readonly List<FlashImportDiagnostic> _notes = [];
        private TimelineSpec[] _scenes = [];
        private int _width, _height, _fps, _items, _morphs;
        private long _bytes, _pixels;
        private SceneCanvasSettings? _canvas;

        private JsonDocument Record()
        {
            token.ThrowIfCancellationRequested();
            int length = input.ReadInt32();
            if (length is <= 0 or > 64 * 1024 * 1024 || (_bytes += length) > 1024L * 1024 * 1024)
                throw new InvalidDataException("q0fla data exceeds the import budget.");
            var data = new byte[length];
            input.BaseStream.ReadExactly(data);
            return JsonDocument.Parse(data);
        }

        public void Read()
        {
            using var header = Record();
            var root = header.RootElement;
            if (root.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("Unknown q0fla protocol.");
            var meta = root.GetProperty("meta");
            _width = meta.GetProperty("stage_width").GetUInt16();
            _height = meta.GetProperty("stage_height").GetUInt16();
            _fps = meta.GetProperty("fps").GetUInt16();
            var count = root.GetProperty("assets").GetInt32();
            var sceneIds = root.GetProperty("scenes").EnumerateArray().Select(s => s.GetProperty("q0rg_id").GetUInt16()).ToArray();
            var timelines = root.GetProperty("timelines");
            if (_width == 0 || _height == 0 || _fps is < 1 or > 120 || count is < 0 or > 65536
                || sceneIds.Length is < 1 or > 128 || sceneIds.Distinct().Count() != sceneIds.Length
                || timelines.GetArrayLength() > MaximumSymbols + sceneIds.Length)
                throw new InvalidDataException("Invalid q0fla document dimensions, frame rate or asset count.");
            AppLog.Info($"q0fla {root.GetProperty("source")} {_width}x{_height} {_fps} FPS, {count} assets");
            foreach (var warning in root.GetProperty("warnings").EnumerateArray())
                _notes.Add(new("q0fla-warning", "q0fla", warning.GetString()!));
            foreach (var font in root.GetProperty("missingFonts").EnumerateArray())
                _notes.Add(new("q0fla-font", font.GetString()!, AnimationMessage("Font unavailable.", "未找到字体。")));
            if (root.GetProperty("media").GetBoolean())
                _notes.Add(new("media-not-converted", "q0fla", AnimationMessage("Audio and video are omitted.", "未导入音频和视频。")));
            _canvas = ReadStageCanvas(new XElement("stage"), _width, _height, _notes);
            if (_canvas is not null)
                _canvas = _canvas with { BackgroundKind = SceneBackgroundKind.Solid, ColorArgb = Rgba(meta.GetProperty("background_color")).ToArgb() };
            var folders = ImportLibraryFolders(commands, new XElement("library",
                new XElement("folders", root.GetProperty("folders").EnumerateArray().Select(folder =>
                    new XElement("DOMFolderItem", new XAttribute("name", folder.GetString()!))))), [], _notes);
            string Folder(JsonElement item) => item.GetProperty("folder").GetString() is { Length: > 0 } path
                ? folders[path] : "";

            for (int i = 0; i < count; i++)
            {
                using var record = Record();
                var asset = record.RootElement;
                string key = asset.GetProperty("id").GetUInt16().ToString(Invariant);
                if (!_assets.TryAdd(key, asset.TryGetProperty("vector", out var vector)
                    ? Vector([vector], asset.GetProperty("gradient")) : BitmapAsset(asset, key, Folder(asset))))
                    throw new InvalidDataException("Duplicate q0fla asset.");
                if (i % 64 == 0) progress?.Report(new("Converting Flash paths", i, count));
            }
            var roots = new Dictionary<ushort, TimelineSpec>();
            foreach (var entry in timelines.EnumerateArray().OrderBy(t => sceneIds.Contains(t.GetProperty("id").GetUInt16())))
            {
                var id = entry.GetProperty("id").GetUInt16();
                var key = id.ToString(Invariant);
                var duration = entry.GetProperty("duration").GetUInt16();
                var layerCount = entry.GetProperty("layers").GetInt32();
                if (duration is 0 or > MaximumFrameCount || layerCount is < 0 or > 4096)
                    throw new InvalidDataException("Invalid q0fla timeline.");
                string name = entry.GetProperty("name").GetString()!;
                if (string.IsNullOrWhiteSpace(name)) name = "#" + key;
                var layers = new XElement("layers");
                var indices = new Dictionary<ushort, int>();
                for (var i = 0; i < layerCount; i++)
                {
                    using var record = Record();
                    layers.Add(Layer(record.RootElement, indices, i, duration));
                }
                var xml = new XElement("DOMTimeline", layers);
                if (sceneIds.Contains(id)) roots.Add(id, new(name, xml, duration));
                else
                {
                    _library.Add(key, new(key, xml, duration));
                    _symbols.Add(key, commands.AddSymbol(name, Folder(entry)));
                }
            }
            _scenes = sceneIds.Select(id => roots.TryGetValue(id, out var spec) ? spec
                : throw new InvalidDataException("Missing q0fla scene.")).ToArray();
            ValidateReferences(_library, _scenes);
        }

        public FlashDocumentImportResult Build(string name)
        {
            var builder = new ImportBuilder(commands, _library, _symbols, _assets, _fps, _notes,
                true, true, false, progress, token, false);
            builder.BuildLibrary(false);
            var offset = _canvas is null ? Vector2.Zero : new Vector2(-VectorUnits.FromPixels(_width / 2f), -VectorUnits.FromPixels(_height / 2f));
            foreach (var scene in _scenes)
            {
                progress?.Report(new("Converting Flash scenes", Item: scene.Name));
                var staging = new DrawingObjectDefinition { Name = scene.Name };
                builder.Build(staging, scene, offset);
                RestoreEditableNativeScene(commands, scene.Name, staging, _fps, _canvas, _notes);
            }
            token.ThrowIfCancellationRequested();
            int frames = _scenes.Max(s => s.Duration);
            var project = commands.CompleteOwned(name, _fps, frames);
            return new(project, project.Name, _fps, frames, _width, _height, _notes.AsReadOnly(), files.AsReadOnly());
        }
    }
}
