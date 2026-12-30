namespace VectorAnimationEngine;

internal sealed partial class VectorScene
{
    // Membership is independent of exposure length, visibility and the playhead. Each list
    // includes hidden objects, in packed index order, as required when copying an entire Cel.
    private Dictionary<int, List<int>>?[] _celObjectsByLayer = [];
    private string[]? _celLayerIds;
    private long _celGeometryRevision = -1;
    private int _celObjectCount = -1;
    private int[] _activeObjectIndices = [];
    private int _activeObjectIndexCount;
    private int[] _activeObjectKeyframes = [];
    private long _activeObjectIndexContentRevision = -1;
    private int _activeObjectIndexFrame = int.MinValue;

    private bool HasCurrentCelIndex => _celObjectCount == ObjectCount
        && _celGeometryRevision == GeometryRevision && _celObjectsByLayer.Length == LayerCount
        && ReferenceEquals(_celLayerIds, LayerIds);

    internal bool TryGetIndexedCelCount(int layer, int sourceFrame, out int count)
    {
        count = 0;
        if (!HasCurrentCelIndex || (uint)layer >= LayerCount) return false;
        count = _celObjectsByLayer[layer]?.GetValueOrDefault(sourceFrame)?.Count ?? 0;
        return true;
    }

    internal IReadOnlyList<int> GetCelObjectIndices(int layer, int sourceFrame)
    {
        if ((uint)layer >= LayerCount) return [];
        EnsureCelIndex();
        return _celObjectsByLayer[layer]?.GetValueOrDefault(sourceFrame) is { } objects ? objects : [];
    }

    internal int[] CopyVisibleCel(int layer, int sourceFrame, int[]? buffer = null)
    {
        if (sourceFrame == int.MinValue) return [];
        var objects = GetCelObjectIndices(layer, sourceFrame);
        if (objects.Count == 0) return [];
        if (buffer is null || buffer.Length != objects.Count) buffer = new int[objects.Count];
        var count = 0;
        foreach (var index in objects)
            if (!ObjectHidden[index]) buffer[count++] = index;
        if (count != buffer.Length) Array.Resize(ref buffer, count);
        return buffer;
    }

    private void EnsureCelIndex()
    {
        if (HasCurrentCelIndex) return;

        var layers = new Dictionary<int, List<int>>?[LayerCount];
        // Imported artwork and cloned Cels typically occupy contiguous runs. Look up the
        // owning list once per run and append in order, even when a Cel has multiple runs.
        for (var index = 0; index < ObjectCount;)
        {
            var layer = ObjectLayer[index];
            var frame = ObjectKeyframeFrame[index];
            var start = index++;
            while (index < ObjectCount && ObjectLayer[index] == layer && ObjectKeyframeFrame[index] == frame)
                index++;
            if (layer >= LayerCount) continue;
            var cels = layers[layer] ??= [];
            if (!cels.TryGetValue(frame, out var objects))
            {
                objects = new List<int>(index - start);
                cels.Add(frame, objects);
            }
            for (var i = start; i < index; i++) objects.Add(i);
        }

        _celObjectsByLayer = layers;
        StampCelIndex();
    }

    private void StampCelIndex()
    {
        _celLayerIds = LayerIds;
        _celObjectCount = ObjectCount;
        _celGeometryRevision = GeometryRevision;
        _activeObjectIndexFrame = int.MinValue;
    }

    // Borrow only for synchronous collection. Materialize on the scene owner
    // before fanning out and finish all readers before the next frame query.
    internal ReadOnlyMemory<int> GetActiveObjectMemory(int frame)
    {
        var count = GetActiveObjectIndices(frame).Length;
        return _activeObjectIndices.AsMemory(0, count);
    }

    internal ReadOnlySpan<int> GetActiveObjectIndices(int frame)
    {
        EnsureCelIndex();
        if (_activeObjectIndexFrame != int.MinValue && _activeObjectIndexContentRevision == ActiveContentRevision)
        {
            // Camera motion within a held exposure doesn't change the visible object set.
            if (_activeObjectIndexFrame != frame) PopulateQueryActiveKeyframes(frame);
            if (_activeObjectIndexFrame == frame
                || _activeObjectKeyframes.AsSpan(0, LayerCount).SequenceEqual(_queryActiveKeyframes))
            {
                _activeObjectIndexFrame = frame;
                return _activeObjectIndices.AsSpan(0, _activeObjectIndexCount);
            }
        }

        if (_activeObjectKeyframes.Length < LayerCount) Array.Resize(ref _activeObjectKeyframes, LayerCount);
        PopulateActiveKeyframeFrames(frame, _activeObjectKeyframes);

        var count = 0;
        for (var layer = 0; layer < LayerCount; layer++)
        {
            var keyframe = _activeObjectKeyframes[layer];
            if (keyframe == int.MinValue || _celObjectsByLayer[layer]?.GetValueOrDefault(keyframe) is not { } objects)
                continue;
            var required = count + objects.Count;
            if (_activeObjectIndices.Length < required)
                Array.Resize(ref _activeObjectIndices, Math.Min(ObjectCount, Math.Max(required, _activeObjectIndices.Length * 2)));
            foreach (var index in objects)
                if (!ObjectHidden[index]) _activeObjectIndices[count++] = index;
        }

        _activeObjectIndexCount = count;
        _activeObjectIndexContentRevision = ActiveContentRevision;
        _activeObjectIndexFrame = frame;
        return _activeObjectIndices.AsSpan(0, count);
    }
}
