namespace VectorAnimationEngine;

// An editor snapshot can watch many inputs with a single invalidation flag.
// The flag owns no model or UI objects. Replacing a watch invalidates its old
// snapshot, including when a symbol is shared by multiple editing contexts.
internal sealed class CompositionWatch
{
    internal bool Changed { get; private set; }
    private WeakReference<DrawingObjectInstanceDefinition>? _onlyPlacement;

    internal void Attach(ref CompositionWatch? slot)
    {
        if (ReferenceEquals(slot, this)) return;
        slot?.Invalidate();
        slot = this;
    }

    // Large graphs do not keep an array of all placement revisions. Remember
    // a single writer without extending the lifetime of a removed placement.
    // Any other writer, structural edit or watch handoff revokes this proof.
    internal void Invalidate(DrawingObjectInstanceDefinition? placement = null)
    {
        if (placement is null) _onlyPlacement = null;
        else if (!Changed) _onlyPlacement = new(placement);
        else if (!ChangedOnly(placement)) _onlyPlacement = null;
        Changed = true;
    }

    internal bool ChangedOnly(DrawingObjectInstanceDefinition placement) =>
        _onlyPlacement is not null && _onlyPlacement.TryGetTarget(out var changed) && ReferenceEquals(changed, placement);
}

internal interface ICompositionDefinition : ITimelineContext
{
    string Id { get; }
    string Name { get; set; }
    string Detail { get; set; }
    bool CanDraw { get; }
    IReadOnlyList<DrawingObjectInstanceDefinition> Instances { get; }
}
