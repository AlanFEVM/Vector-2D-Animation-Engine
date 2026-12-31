using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private sealed partial class Q0Reader
    {
        private static Color Rgba(JsonElement c) => Color.FromArgb(c.GetProperty("a").GetByte(),
            c.GetProperty("r").GetByte(), c.GetProperty("g").GetByte(), c.GetProperty("b").GetByte());
        private static string Rgb(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        private static float F(JsonElement data, string key)
        {
            float value = data.GetProperty(key).GetSingle();
            return float.IsFinite(value) ? value : throw new InvalidDataException("Non-finite q0fla coordinate.");
        }

        private DrawingObjectDefinition BitmapAsset(JsonElement asset, string key, string folder)
        {
            int w = asset.GetProperty("width").GetUInt16(), h = asset.GetProperty("height").GetUInt16();
            if (!BitmapImageFormats.TryValidateDecodedBudget(w, h, out var error)) throw new InvalidDataException(error);
            if ((_pixels += (long)w * h * 4) > 512L * 1024 * 1024) throw new InvalidDataException("q0fla bitmap budget exceeded.");
            var file = Path.Combine(Path.GetTempPath(), $"v2d-flash-{Guid.NewGuid():N}.png");
            files.Add(file);
            using (var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new byte[w * 4];
                    for (int y = 0; y < h; y++)
                    {
                        token.ThrowIfCancellationRequested();
                        input.BaseStream.ReadExactly(row);
                        for (int x = 0; x < row.Length; x += 4) (row[x], row[x + 2]) = (row[x + 2], row[x]);
                        Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
                    }
                }
                finally { bitmap.UnlockBits(data); }
                bitmap.Save(file, ImageFormat.Png);
            }
            var name = asset.GetProperty("name").GetString()?.Split('/')[^1];
            if (string.IsNullOrWhiteSpace(name) || name.Length > VectorProject.MaxImageAssetNameLength) name = "Bitmap " + key;
            var settings = BitmapImageImportSettings.Default with
                { Compression = ImageCompression.LosslessPng, FilterMode = ImageFilterMode.Point, Mipmaps = false };
            var image = commands.AddImage(name, file, w, h, 96, settings, folder)
                ?? throw new InvalidDataException("Invalid q0fla image " + name);
            var leaf = new DrawingObjectDefinition { Name = name };
            leaf.Scene.CreateEmpty(frameCount: 1);
            var size = new SizeF(VectorUnits.FromPixels(w), VectorUnits.FromPixels(h));
            leaf.Scene.AddBitmapObject(0, new PointF(size.Width / 2, size.Height / 2),
                new BitmapObjectData { ImageAssetId = image.Id, PlacedSize = size });
            return leaf;
        }

        // Use the native path extractor's paint vocabulary. No SVG file, Flash
        // edge decoding or q0 raster pass is needed for these cubic contours.
        private DrawingObjectDefinition Vector(IEnumerable<JsonElement> vectors, JsonElement gradient,
            List<FlashImportDiagnostic> notes, System.Drawing.Drawing2D.GraphicsPath? geometry = null)
        {
            var leaf = DrawingObjectDefinition.CreateForImport("Shape");
            leaf.Scene.CreateEmpty(frameCount: 1);
            var source = new XElement("svg");
            if (gradient.ValueKind == JsonValueKind.Object)
            {
                var m = gradient.GetProperty("transform");
                var matrix = new[] { F(m,"a11") / 819.2f, F(m,"a21") / 819.2f, F(m,"a12") / 819.2f,
                    F(m,"a22") / 819.2f, F(m,"tx"), F(m,"ty") };
                var paint = new XElement(gradient.GetProperty("kind").GetString() == "Linear" ? "linearGradient" : "radialGradient",
                    new XAttribute("id", "g"), new XAttribute("spreadMethod", "pad"), new XAttribute("color-interpolation", "sRGB"),
                    new XAttribute("gradientTransform", "matrix(" + string.Join(" ", matrix.Select(Format)) + ")"));
                foreach (var stop in gradient.GetProperty("stops").EnumerateArray())
                {
                    var c = Rgba(stop.GetProperty("color"));
                    paint.Add(new XElement("stop", new XAttribute("offset", F(stop,"position")),
                        new XAttribute("stop-color", Rgb(c)), new XAttribute("stop-opacity", c.A / 255f)));
                }
                source.Add(new XElement("defs", paint));
            }
            foreach (var v in vectors)
            {
                var d = geometry is null ? v.GetProperty("d").GetString() : null;
                if (geometry is null && string.IsNullOrEmpty(d)) continue;
                if (v.GetProperty("fill") is { ValueKind: JsonValueKind.Object } fill)
                {
                    var c = Rgba(fill);
                    bool shaded = gradient.ValueKind == JsonValueKind.Object;
                    source.Add(new XElement("path", d is null ? null : new XAttribute("d", d), new XAttribute("fill", shaded ? "url(#g)" : Rgb(c)),
                        new XAttribute("fill-opacity", shaded ? 1 : c.A / 255f)));
                }
                if (v.GetProperty("stroke") is { ValueKind: JsonValueKind.Object } stroke)
                {
                    var c = Rgba(stroke.GetProperty("color"));
                    source.Add(new XElement("path", d is null ? null : new XAttribute("d", d), new XAttribute("stroke", Rgb(c)),
                        new XAttribute("stroke-opacity", c.A / 255f), new XAttribute("stroke-width", F(stroke,"width")),
                        new XAttribute("stroke-linecap", stroke.GetProperty("cap").GetString()!.ToLowerInvariant()),
                        new XAttribute("stroke-linejoin", stroke.GetProperty("join").GetString()!.ToLowerInvariant())));
                }
            }
            AppendNativeShapeSource(commands, leaf.Scene, source, "q0fla", notes, true, progress, token, 0, 0, geometry);
            leaf.Scene.CompleteDeferredBuild();
            return leaf;
        }

        private XElement Layer(JsonElement data, Dictionary<ushort, int> indices, int index, int duration,
            ushort owner, Q0GlowSource glows)
        {
            var meta = data.GetProperty("meta");
            var frames = new XElement("frames");
            var layer = new XElement("DOMLayer", new XAttribute("name", data.GetProperty("name").GetString()!),
                new XAttribute("layerType", meta.GetProperty("kind").GetString()!.ToLowerInvariant()),
                new XAttribute("visible", !meta.GetProperty("hidden").GetBoolean()),
                new XAttribute("locked", meta.GetProperty("locked").GetBoolean()), frames);
            var parent = meta.GetProperty("mask_layer_id");
            if (parent.ValueKind == JsonValueKind.Null) parent = meta.GetProperty("parent_folder_id");
            if (parent.ValueKind != JsonValueKind.Null)
                layer.SetAttributeValue("parentLayerIndex", indices.TryGetValue(parent.GetUInt16(), out var p) ? p
                    : throw new InvalidDataException("Invalid q0fla layer parent."));
            var layerId = data.GetProperty("id").GetUInt16();
            indices.Add(layerId, index);
            var previousEnd = 0;
            List<MorphInput>? morphs = null;
            foreach (var frame in data.GetProperty("frames").EnumerateArray())
            {
                int start = frame.GetProperty("start").GetUInt16(), end = frame.GetProperty("end").GetUInt16();
                if (start < previousEnd || end <= start || end > duration) throw new InvalidDataException("Invalid q0fla exposure.");
                previousEnd = end;
                var elements = new XElement("elements");
                // ImportBuilder visits the frontmost item first.
                foreach (var item in frame.GetProperty("items").EnumerateArray().Reverse())
                {
                    token.ThrowIfCancellationRequested();
                    if (++_items > MaximumElements) throw new InvalidDataException("Too many q0fla placements.");
                    var symbol = item.GetProperty("symbol").GetBoolean();
                    string key = item.GetProperty("id").GetUInt16().ToString(Invariant);
                    if (item.GetProperty("morph") is { ValueKind: JsonValueKind.Array } morph)
                    {
                        key = "m" + ++_morphs;
                        morphs ??= new(16);
                        morphs.Add(new(key, morph));
                        if (morphs.Count == 16) FlushMorphs(morphs);
                    }
                    var m = item.GetProperty("matrix");
                    var placement = new XElement(symbol ? "DOMSymbolInstance" : "DOMBitmapInstance",
                        new XAttribute("libraryItemName", key), new XElement("matrix", new XElement("Matrix",
                            new XAttribute("a", F(m,"a11")), new XAttribute("b", F(m,"a21")),
                            new XAttribute("c", F(m,"a12")), new XAttribute("d", F(m,"a22")),
                            new XAttribute("tx", F(m,"tx")), new XAttribute("ty", F(m,"ty")))));
                    if (symbol)
                    {
                        placement.SetAttributeValue("symbolType", "graphic");
                        var local = item.GetProperty("local").EnumerateArray().Select(t => t.GetInt32()).ToArray();
                        if (local.Length != 0)
                        {
                            if (local.Length != end - start) throw new InvalidDataException("Invalid q0fla playback.");
                            placement.AddAnnotation(new Q0Playback(local));
                        }
                    }
                    Q0SourceFilters? source = null;
                    if (symbol && item.TryGetProperty("glowSource", out var origin))
                    {
                        // Keep morph warnings ahead of any subsequent filter diagnostics.
                        if (morphs is { Count: > 0 }) FlushMorphs(morphs);
                        source = glows.Resolve(owner, layerId, start, item.GetProperty("id").GetUInt16(), origin);
                    }
                    Appearance(placement, item.GetProperty("fx"), source);
                    elements.Add(placement);
                }
                frames.Add(new XElement("DOMFrame", new XAttribute("index", start), new XAttribute("duration", end - start), elements));
            }
            if (morphs is { Count: > 0 }) FlushMorphs(morphs);
            return layer;
        }

        private static void Appearance(XElement element, JsonElement fx, Q0SourceFilters? original)
        {
            element.SetAttributeValue("blendMode", fx.GetProperty("blend_mode").GetString()!.ToLowerInvariant());
            var opacity = F(fx,"opacity");
            var tint = fx.GetProperty("tint");
            if (opacity != 1 || tint.ValueKind == JsonValueKind.Object)
            {
                var color = new XElement("Color", new XAttribute("alphaMultiplier", opacity));
                if (tint.ValueKind == JsonValueKind.Object)
                {
                    color.SetAttributeValue("tintColor", Rgb(Rgba(tint.GetProperty("color"))));
                    color.SetAttributeValue("tintMultiplier", F(tint,"amount"));
                }
                element.Add(new XElement("color", color));
            }
            if (original is not null)
            {
                if (original.Stack is { } stack) element.AddAnnotation(stack);
                return;
            }
            var filters = new XElement("filters");
            foreach (var (key, type) in new[] { ("blur","BlurFilter"), ("glow","GlowFilter"), ("shadow","DropShadowFilter") })
            {
                var value = fx.GetProperty(key);
                if (value.ValueKind == JsonValueKind.Null) continue;
                var filter = new XElement(type, new XAttribute("quality", value.GetProperty("quality").GetByte()),
                    new XAttribute("blurX", F(value, key == "shadow" ? "blur_radius" : "radius_x")),
                    new XAttribute("blurY", F(value, key == "shadow" ? "blur_radius" : "radius_y")));
                if (key != "blur")
                {
                    var c = Rgba(value.GetProperty("color"));
                    filter.SetAttributeValue("color", Rgb(c));
                    filter.SetAttributeValue("alpha", c.A / 255f);
                    filter.SetAttributeValue("strength", F(value,"strength"));
                }
                if (key == "shadow")
                {
                    float x = F(value,"offset_x"), y = F(value,"offset_y");
                    filter.SetAttributeValue("angle", MathF.Atan2(y,x) * 180 / MathF.PI);
                    filter.SetAttributeValue("distance", MathF.Sqrt(x*x + y*y));
                }
                filters.Add(filter);
            }
            if (filters.HasElements) element.Add(filters);
        }
    }
}
