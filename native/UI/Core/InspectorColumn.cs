namespace VectorAnimationEngine;

/// <summary>Declare the order once, including sections temporarily hosted on another page.</summary>
internal sealed class InspectorColumn
{
    private readonly Control _content;
    private readonly Control[] _order;

    public InspectorColumn(ThemedScrollPanel page, params UiSection[] sections)
    {
        _content = page.Content;
        _order = sections.Select(section => section.Control).ToArray();
        UiComposition.MountVertical(_content, sections);
    }

    public void RestoreOrder() => UiComposition.OrderVertical(_content, _order);
}
