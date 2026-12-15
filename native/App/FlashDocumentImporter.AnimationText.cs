using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private static readonly XNamespace TextLayout = "http://ns.adobe.com/textLayout/2008";

    private static bool IsTextFlowNode(XElement node, XNamespace xfl)
    {
        if (node.Name.Namespace != TextLayout) return false;
        var flow = node.AncestorsAndSelf(TextLayout + "TextFlow").FirstOrDefault();
        var parent = flow?.Parent;
        if (parent?.Name == xfl + "tlfTextObject") parent = parent.Parent;
        return parent?.Name == xfl + "markup" && parent.Parent?.Name == xfl + "DOMTLFText";
    }

    private static void PrepareTextFlow(XElement text, string location, List<FlashImportDiagnostic> diagnostics)
    {
        var ns = text.Name.Namespace;
        var markup = Child(text, "markup") ?? throw Failure(location, "Missing TLF markup.");
        var wrapper = Child(markup, "tlfTextObject") ?? markup;
        if (wrapper != markup) EnsureChildNames(markup, location, "tlfTextObject");
        EnsureChildNames(wrapper, location, "TextFlow");
        var flow = Child(wrapper, "TextFlow");
        if (flow?.Name != TextLayout + "TextFlow"
            || flow.Descendants().Any(n => n.Name.Namespace != TextLayout
                || n.Name.LocalName is not ("div" or "p" or "span" or "br" or "a" or "tab")
                || n.Name.LocalName == "p" && n.Ancestors(TextLayout + "p").Any())
            || flow.DescendantNodes().OfType<XText>().Any(node =>
                !string.IsNullOrWhiteSpace(node.Value) && !node.Ancestors(TextLayout + "p").Any()))
            throw Failure(location, "Unsupported TLF layout or embedded content.");

        var runs = new XElement(ns + "textRuns");
        var length = 0;
        void AddRun(XElement node, string characters)
        {
            if (characters.Length == 0) return;
            length += characters.Length;
            if (length > TextGeometry.MaximumContentCharacters) throw Failure(location, "TLF text exceeds the native text limit.");
            string Inherit(string key, string fallback)
            {
                var value = node.AncestorsAndSelf().TakeWhile(e => e.Name.Namespace == TextLayout)
                    .Select(e => (string?)e.Attribute(key)).FirstOrDefault(v => v != null) ?? fallback;
                if (value.Length > 1024) throw Failure(location, "Invalid TLF attribute: " + key);
                return value;
            }
            var style = new XElement(ns + "DOMTextAttrs",
                new XAttribute("face", Inherit("fontFamily", TextGeometry.FallbackFontFamilyName)),
                new XAttribute("size", Inherit("fontSize", "12")),
                new XAttribute("fillColor", Inherit("color", "#000000")),
                new XAttribute("alpha", Inherit("textAlpha", "1")),
                new XAttribute("bold", Inherit("fontWeight", "normal") == "bold"),
                new XAttribute("italic", Inherit("fontStyle", "normal") == "italic"),
                new XAttribute("alignment", Inherit("textAlign", "left")));
            runs.Add(new XElement(ns + "DOMTextRun", new XElement(ns + "characters", characters),
                new XElement(ns + "textAttrs", style)));
        }
        var first = true;
        foreach (var paragraph in flow.Descendants(TextLayout + "p"))
        {
            if (!first) AddRun(paragraph, "\n");
            first = false;
            foreach (var node in paragraph.DescendantNodes())
            {
                if (node is XText value && (value.Parent?.Name == TextLayout + "span" || !string.IsNullOrWhiteSpace(value.Value)))
                    AddRun(value.Parent!, value.Value);
                else if (node is XElement line && line.Name.LocalName is "br" or "tab")
                    AddRun(line, line.Name.LocalName == "br" ? "\n" : "\t");
            }
        }
        if (!runs.HasElements) throw Failure(location, "No supported TLF text runs.");
        var left = Number(text, "left", 0, -2_000_000, 2_000_000) / 20;
        var top = Number(text, "top", 0, -2_000_000, 2_000_000) / 20;
        text.SetAttributeValue("width", Format(Number(text, "right", 0, -2_000_000, 2_000_000) / 20 - left));
        text.SetAttributeValue("height", Format(Number(text, "bottom", 0, -2_000_000, 2_000_000) / 20 - top));
        if (left != 0 || top != 0)
        {
            var translated = Matrix3x2.CreateTranslation(left, top) * ReadMatrix(text);
            var matrix = Child(text, "matrix");
            if (matrix is null) text.Add(matrix = new XElement(ns + "matrix"));
            var value = Child(matrix, "Matrix");
            if (value is null) matrix.Add(value = new XElement(ns + "Matrix"));
            value.SetAttributeValue("tx", Format(translated.M31));
            value.SetAttributeValue("ty", Format(translated.M32));
        }
        text.Name = ns + "DOMStaticText";
        Child(text, "tlfFonts")?.Remove();
        markup.ReplaceWith(runs);
        diagnostics.Add(new("tlf-text-approximated", location, AnimationMessage(
            "TLF paragraphs, text and colors use native layout. Font metrics, line breaks and spacing may differ.",
            "TLF 段落、文字与颜色采用原生排版，字体尺寸、换行和间距可能有差异。")));
    }

    // Legacy conversion writes these even when the author never changed layout.
    private static bool IsDefaultTextLayoutAttribute(XElement style, XAttribute attribute) =>
        attribute.Name.Namespace == XNamespace.None && attribute.Name.LocalName switch
        {
            "characterPosition" => attribute.Value == "normal",
            "rotation" or "useScreenSpacing" => !Boolean(style, attribute.Name.LocalName, false),
            "leftMargin" or "rightMargin" or "indent" or "letterSpacing" => Number(style, attribute.Name.LocalName, 0) == 0,
            _ => false
        };

    private sealed partial class ImportBuilder
    {
        private void AppendFlashText(VectorScene scene, TextObjectData data, int color, float spacing, string location)
        {
            var size = data.LayoutSize;
            if (spacing == 0 || !data.Content.Contains('\n'))
            {
                scene.AppendTextObject(0, new PointF(size.Width / 2, size.Height / 2), size, 0, data, color);
                return;
            }

            // Auto-expanding horizontal text has explicit breaks and no soft
            // wraps. Divide the authored box into equal single-style lines,
            // reserving leading only between lines, before the instance matrix.
            var lines = data.Content.Split('\n');
            if (lines.Length - 1 > MaximumElements - _elements)
                throw Failure(location, "Too many imported visual elements.");
            _elements += lines.Length - 1;
            var gap = VectorUnits.FromPixels(spacing);
            var height = (size.Height - gap * (lines.Length - 1)) / lines.Length;
            if (height < 1 || height + gap <= 0 || height > TextGeometry.MaximumLayoutDimension)
                throw Failure(location, "Static-text lineSpacing does not fit the authored text box.");
            var lineSize = new SizeF(size.Width, height);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = data with { Content = lines[i], LayoutSize = lineSize };
                scene.AppendTextObject(0, new PointF(size.Width / 2, height / 2 + i * (height + gap)),
                    lineSize, 0, line, color);
            }
            diagnostics.Add(new("text-leading-mapped", location, AnimationMessage(
                "Explicit lines use separate editable text objects to preserve line spacing. Check font metrics.",
                "已按原行距将显式换行拆成可编辑文本行，请复核字体度量。")));
        }
    }

    private static TextHorizontalAlignment ReadTextAlignment(XElement style, string location, bool animationOnly)
        => Text(style, "alignment", "left") switch
        {
            "left" => TextHorizontalAlignment.Left,
            "center" => TextHorizontalAlignment.Center,
            "right" => TextHorizontalAlignment.Right,
            "start" or "justify" or "justified" when animationOnly => TextHorizontalAlignment.Left,
            "end" when animationOnly => TextHorizontalAlignment.Right,
            _ => throw Failure(location, "Static text alignment is not mapped.")
        };

    private static TextObjectData MapTextRuns(TextObjectData basis, XElement[] runs, string location)
    {
        var content = new StringBuilder();
        var colors = ImmutableList.CreateBuilder<TextColorRange>();
        var paragraphs = ImmutableSortedDictionary.CreateBuilder<int, TextHorizontalAlignment>();
        foreach (var run in runs)
        {
            var style = Child(Child(run, "textAttrs"), "DOMTextAttrs") ?? throw Failure(location, "Missing text run style.");
            if (style.HasElements) throw Failure(location, "Unsupported text style content.");
            _ = Number(style, "alpha", 1, 0, 1);
            _ = Number(style, "lineSpacing", 0);
            _ = Number(style, "size", 12, 0);
            _ = Number(style, "bitmapSize", 240, 0);
            var characters = Child(run, "characters")!.Value.Replace("\r\n", "\n").Replace('\r', '\n');
            if (content.Length + characters.Length > TextGeometry.MaximumContentCharacters)
                throw Failure(location, "Flash text exceeds the native text limit.");
            var alignment = ReadTextAlignment(style, location, true);
            if (alignment != basis.Alignment)
                for (var i = 0; i < characters.Length; i++)
                    if (i == 0 ? content.Length == 0 || content[^1] == '\n' : characters[i - 1] == '\n')
                        paragraphs[content.Length + i] = alignment;
            var paint = Text(style, "fillColor", "#000000");
            if (paint.Length != 7 || paint[0] != '#' || !int.TryParse(paint[1..], NumberStyles.HexNumber, Invariant, out var rgb))
                throw Failure(location, "Invalid text run color.");
            colors.Add(new TextColorRange(content.Length, characters.Length, rgb));
            content.Append(characters);
        }
        return basis with { Content = content.ToString(), ColorRanges = colors.ToImmutable(),
            ParagraphAlignments = paragraphs.Count == 0 ? null : paragraphs.ToImmutable() };
    }
}
