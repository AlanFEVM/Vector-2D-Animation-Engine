namespace VectorAnimationEngine;

// An editor snapshot can watch many inputs with a single invalidation flag.
// The flag owns no model or UI objects. Replacing a watch invalidates its old
// snapshot, including when a symbol is shared by multiple editing contexts.
internal sealed class CompositionWatch
{
    internal bool Changed { get; private set; }

    internal void Attach(ref CompositionWatch? slot)
    {
        if (ReferenceEquals(slot, this)) return;
        slot?.Invalidate();
        slot = this;
    }

    internal void Invalidate() => Changed = true;
}

internal interface ICompositionDefinition : ITimelineContext
{
    string Id { get; }
    string Name { get; set; }
    string Detail { get; set; }
    bool CanDraw { get; }
    IReadOnlyList<DrawingObjectInstanceDefinition> Instances { get; }
}
