using System.Collections.Immutable;

namespace VectorAnimationEngine;

internal enum TextFontStyle : byte
{
    Regular,
    Bold,
    Italic,
    BoldItalic
}

internal enum TextHorizontalAlignment : byte
{
    Left,
    Center,
    Right
}

internal readonly record struct TextColorRange(int Start, int Length, int Rgb)
{
    internal int End => Start + Length;
}

internal sealed record TextObjectData(
    string Content,
    string FontFamilyName,
    float FontSizePoints,
    TextFontStyle FontStyle,
    TextHorizontalAlignment Alignment,
    SizeF LayoutSize)
{
    public float MinimumLayoutHeight { get; init; }
    public ImmutableList<TextColorRange>? ColorRanges { get; init; }
    public ImmutableSortedDictionary<int, TextHorizontalAlignment>? ParagraphAlignments { get; init; }

    internal TextHorizontalAlignment AlignmentAt(int paragraphStart) =>
        ParagraphAlignments?.GetValueOrDefault(paragraphStart, Alignment) ?? Alignment;

    internal IEnumerable<int> ParagraphStarts()
    {
        yield return 0;
        for (var index = 0; index < Content.Length; index++)
            if (Content[index] == '\n') yield return index + 1;
    }

    internal int ParagraphStartAt(int position) =>
        position == 0 ? 0 : Content.LastIndexOf('\n', position - 1) + 1;

    internal TextObjectData AlignSelection(int start, int length, TextHorizontalAlignment alignment)
    {
        var first = ParagraphStartAt(start);
        var last = length == 0 ? first : ParagraphStartAt(start + length - 1);
        var alignments = ParagraphAlignments ?? ImmutableSortedDictionary<int, TextHorizontalAlignment>.Empty;
        foreach (var paragraph in ParagraphStarts())
        {
            if (paragraph < first || paragraph > last) continue;
            alignments = alignment == Alignment ? alignments.Remove(paragraph) : alignments.SetItem(paragraph, alignment);
        }
        return this with { ParagraphAlignments = alignments.Count == 0 ? null : alignments };
    }

    internal TextObjectData ColorSelection(int start, int length, int rgb)
    {
        var end = start + length;
        var colors = ImmutableList.CreateBuilder<TextColorRange>();
        foreach (var range in ColorRanges ?? ImmutableList<TextColorRange>.Empty)
        {
            if (range.Start < start)
                colors.Add(range with { Length = Math.Min(range.End, start) - range.Start });
            if (range.End > end)
                colors.Add(new TextColorRange(Math.Max(range.Start, end), range.End - Math.Max(range.Start, end), range.Rgb));
        }
        colors.Add(new TextColorRange(start, length, rgb));
        colors.Sort(Comparer<TextColorRange>.Create((a, b) => a.Start.CompareTo(b.Start)));
        return this with { ColorRanges = colors.ToImmutable() };
    }

    internal TextObjectData ReplaceContent(string content)
    {
        if (content == Content) return this;
        var updated = this with { Content = content };
        if (ColorRanges is null && ParagraphAlignments is null) return updated;

        var start = 0;
        var commonLength = Math.Min(Content.Length, content.Length);
        while (start < commonLength && Content[start] == content[start]) start++;
        var oldEnd = Content.Length;
        var newEnd = content.Length;
        while (oldEnd > start && newEnd > start && Content[oldEnd - 1] == content[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }
        var delta = newEnd - oldEnd;
        int MapBoundary(int boundary) => boundary <= start ? boundary
            : boundary >= oldEnd ? boundary + delta : newEnd;
        if (ColorRanges is { } ranges)
        {
            var colors = ImmutableList.CreateBuilder<TextColorRange>();
            foreach (var range in ranges)
            {
                var from = MapBoundary(range.Start);
                var to = MapBoundary(range.End);
                if (to > from) colors.Add(new TextColorRange(from, to - from, range.Rgb));
            }
            updated = updated with { ColorRanges = colors.Count == 0 ? null : colors.ToImmutable() };
        }
        if (ParagraphAlignments is not null)
        {
            var alignments = ImmutableSortedDictionary.CreateBuilder<int, TextHorizontalAlignment>();
            foreach (var paragraph in updated.ParagraphStarts())
            {
                var oldPosition = paragraph <= start ? paragraph : paragraph < newEnd ? start : paragraph - delta;
                var alignment = AlignmentAt(ParagraphStartAt(oldPosition));
                if (alignment != Alignment) alignments.Add(paragraph, alignment);
            }
            updated = updated with { ParagraphAlignments = alignments.Count == 0 ? null : alignments.ToImmutable() };
        }
        return updated;
    }
}
