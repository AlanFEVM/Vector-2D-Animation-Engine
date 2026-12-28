using System.Text.Json;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    // A matched key can have no filters (for example, before a glow fades in).
    // Keep that distinct from an unmatched key, which needs the q0 fallback.
    private sealed record Q0SourceFilters(SymbolFlashFilterStack? Stack);

    // q0s has one outer glow per placement. The ZIP still has the authored
    // stack. Read only timelines that actually need it, through the same
    // bounded XFL reader as native import. Geometry and playback stay with q0.
    private sealed class Q0GlowSource : IDisposable
    {
        private readonly string _path;
        private readonly ushort[] _scenes;
        private readonly List<FlashImportDiagnostic> _notes;
        private readonly CancellationToken _token;
        private readonly Dictionary<ushort, string> _names = [];
        private readonly HashSet<string> _ambiguous = new(StringComparer.Ordinal);
        private readonly Dictionary<(int Layer, int Frame, string Target), List<XElement>> _instances = [];
        private XflSource? _archive;
        private XElement[]? _roots;
        private ushort? _owner;
        private bool _unavailable, _restored, _fallback, _held, _omitted;

        internal Q0GlowSource(string path, ushort[] scenes, JsonElement timelines,
            List<FlashImportDiagnostic> notes, CancellationToken token)
        {
            _path = Path.GetFullPath(path);
            _scenes = scenes;
            _notes = notes;
            _token = token;
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var timeline in timelines.EnumerateArray())
            {
                var id = timeline.GetProperty("id").GetUInt16();
                if (Array.IndexOf(scenes, id) >= 0) continue;
                var folder = timeline.GetProperty("folder").GetString();
                var name = (string.IsNullOrEmpty(folder) ? "" : folder + "/") + timeline.GetProperty("name").GetString();
                if (!unique.Add(name)) _ambiguous.Add(name);
                _names.Add(id, name);
            }
        }

        internal Q0SourceFilters? Resolve(ushort owner, int layer, int frame, ushort target, JsonElement origin)
        {
            if (_unavailable) return null;
            var location = $"{_names.GetValueOrDefault(owner, $"Scene {owner}")}/{layer}/{frame}";
            try
            {
                if (_archive is null)
                {
                    if (!IsZipContainer(_path)) { _unavailable = true; return null; }
                    _archive = new XflSource(_path);
                }
                if (_owner != owner)
                {
                    _owner = owner;
                    _instances.Clear();
                    try { IndexTimeline(owner); }
                    catch { _instances.Clear(); throw; }
                }
                if (!_names.TryGetValue(target, out var name) || _ambiguous.Contains(name))
                    throw Failure(location, "Ambiguous glow target.");
                var key = origin.GetProperty("key").GetUInt16();
                var slot = origin.GetProperty("slot").GetInt32();
                if (key > frame) throw Failure(location, "Invalid source key.");
                var source = At(key, origin.GetProperty("count").GetInt32());
                var stack = source.Stack;
                bool hasGlow = stack?.HasGlow == true;
                if (origin.TryGetProperty("to", out var end))
                {
                    var to = end.GetUInt16();
                    var t = origin.GetProperty("t").GetSingle();
                    if (to <= frame || !float.IsFinite(t)) throw Failure(location, "Invalid tween sample.");
                    var destination = At(to, origin.GetProperty("endCount").GetInt32()).Stack;
                    hasGlow |= destination?.HasGlow == true;
                    if (TrySampleFlashStack(stack, destination, Math.Clamp(t, 0, 1), out var sampled))
                        stack = sampled;
                    else if (!_held)
                    {
                        _held = true;
                        _notes.Add(new("filter-keyframes-retained", location, AnimationMessage(
                            "Incompatible glow stacks hold their starting parameters until the next key.",
                            "发光滤镜链的结构发生变化，参数保持至下一关键帧。")));
                    }
                }
                if (!hasGlow) throw Failure(location, "The original placement has no matching glow.");
                if (!_restored)
                {
                    _restored = true;
                    _notes.Add(new("flash-glow-source", location, AnimationMessage(
                        "Matched glow filters use the original FLA parameters and order, overriding q0fla's simplified glow.",
                        "已匹配的发光使用 FLA 原始参数和顺序，覆盖 q0fla 简化的发光。")));
                }
                return ReferenceEquals(stack, source.Stack) ? source : new Q0SourceFilters(stack);

                Q0SourceFilters At(int index, int count)
                {
                    if (!_instances.TryGetValue((layer, index, name), out var placements)
                        || placements.Count != count || (uint)slot >= (uint)count)
                        throw Failure(location, "Could not identify the original glow placement.");
                    var placement = placements[slot];
                    if (placement.Annotation<Q0SourceFilters>() is { } cached) return cached;
                    var filters = Children(Child(placement, "filters")).Take(33).ToArray();
                    if (filters.Length > 32) throw Failure(location, "Too many filters.");
                    var mapped = new List<SymbolFlashFilter>(filters.Length);
                    foreach (var filter in filters)
                    {
                        // q0 ignores these effects too. Do not lose the supported
                        // glow stack merely because a sibling is unsupported.
                        if (filter.Name.LocalName is "GlowFilter" or "BlurFilter" or "DropShadowFilter" or "AdjustColorFilter")
                            mapped.Add(ReadFlashFilter(filter, location));
                        else if (!_omitted)
                        {
                            _omitted = true;
                            _notes.Add(new("flash-effect-omitted", location, AnimationMessage(
                                "Unsupported effects alongside glow were omitted, including ",
                                "已略过发光旁不支持的滤镜，包括 ") + filter.Name.LocalName));
                        }
                    }
                    var result = new Q0SourceFilters(mapped.Count == 0 ? null : new SymbolFlashFilterStack(mapped.ToArray()));
                    placement.AddAnnotation(result);
                    return result;
                }
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                if (_archive is null) _unavailable = true;
                if (!_fallback)
                {
                    _fallback = true;
                    _notes.Add(new("flash-glow-fallback", location, AnimationMessage(
                        "Some original glow stacks could not be matched. Kept q0fla's appearance. ",
                        "部分发光无法匹配原始滤镜链，保留 q0fla 的效果。") + error.Message));
                }
                return null;
            }
        }

        private void IndexTimeline(ushort owner)
        {
            XElement? timeline;
            var scene = Array.IndexOf(_scenes, owner);
            if (scene >= 0)
            {
                _roots ??= Children(Child(_archive!.ReadXml("DOMDocument.xml", true), "timelines"), "DOMTimeline").ToArray();
                if (_roots.Length != _scenes.Length) return;
                timeline = _roots[scene];
            }
            else
            {
                if (!_names.TryGetValue(owner, out var name) || _ambiguous.Contains(name)) return;
                var symbol = _archive!.ReadXml($"LIBRARY/{name}.xml", true);
                if (symbol.Name.LocalName != "DOMSymbolItem" || Required(symbol, "name").Replace('\\', '/') != name) return;
                timeline = Child(Child(symbol, "timeline"), "DOMTimeline");
            }
            // q0fla assigns layer IDs before removing cameras or reversing the
            // render order. Only compare placements of the same symbol at one key.
            int layer = 0, total = 0;
            foreach (var row in Children(Child(timeline, "layers"), "DOMLayer"))
            {
                layer++;
                foreach (var key in Children(Child(row, "frames"), "DOMFrame"))
                {
                    _token.ThrowIfCancellationRequested();
                    var index = Integer(key, "index", 0, 0, MaximumFrameCount - 1);
                    if (Child(key, "elements") is not { } elements) continue;
                    foreach (var item in elements.Descendants().Where(x => x.Name.LocalName == "DOMSymbolInstance"))
                    {
                        _token.ThrowIfCancellationRequested();
                        if (++total > MaximumElements) throw Failure("library", "Too many glow placements.");
                        var lookup = (layer, index, Required(item, "libraryItemName").Replace('\\', '/'));
                        if (!_instances.TryGetValue(lookup, out var list)) _instances.Add(lookup, list = []);
                        list.Add(item);
                    }
                }
            }
        }

        public void Dispose() => _archive?.Dispose();
    }
}
