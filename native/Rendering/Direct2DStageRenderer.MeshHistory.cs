using System.Numerics;
using System.Runtime.InteropServices;
using Vector2D.RenderCore;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    // A scene can be rebuilt in place, or rebound to a different immutable frame.
    // Keep no document references in history. The fast revision key is valid only
    // for the current binding; switching bindings requires exact content equality.
    private sealed class MeshData
    {
        public GpuTriangleStream? Stream;
        public int Vertices;
        public float Precision;
        public int[]? Description;
        public SymbolFilters[] Filters = [];
        public Vector3[] BasePose = [];
        public Vector3[] CurrentPose = [];
        public Vector4[] Poses = [];
        public readonly Dictionary<(int, int), List<MeshRun>> Runs = [];
        public readonly Dictionary<int, Vector4> GradientEndpoints = [];
        public readonly Dictionary<int, int> FilterAnchors = [];
        public readonly List<int[]> ClipGroups = [];
        public readonly Dictionary<int, (int Anchor, Vector4 Bounds)> ColorGroups = [];
        public long Size => (Stream?.UploadedBytes ?? 0) + 4L * (Description?.Length ?? 0)
            + BasePose.Length * 40L + ClipGroups.Sum(group => 32L + 4L * group.Length)
            + 64L * (GradientEndpoints.Count + ColorGroups.Count + FilterAnchors.Count)
            + Runs.Values.Sum(runs => 96L + runs.Sum(run => 96L + 64L * run.Groups.Length
                + System.Runtime.CompilerServices.Unsafe.SizeOf<SymbolFilters>()))
            + Filters.Length * (long)System.Runtime.CompilerServices.Unsafe.SizeOf<SymbolFilters>();
    }

    private const int MeshDescriptionLimit = 4 * 1024 * 1024;
    private const long MeshHistoryBudget = 192L * 1024 * 1024;
    private readonly List<MeshData> _meshHistory = [];
    private readonly List<int> _meshDescription = [];
    private readonly List<SymbolFilters> _meshFilters = [];
    private readonly List<int> _meshChanges = [];
    internal long MeshHistoryHits { get; private set; }
    internal long MeshRebindings { get; private set; }
    internal int MeshHistoryCount => _meshHistory.Count;

    private void ArchiveMesh()
    {
        if (_mesh.Stream is null) return;
        if (_mesh.Description is null || _mesh.Size > MeshHistoryBudget)
        {
            _mesh.Stream.Dispose();
            return;
        }
        // Only immutable buffers and pose data are worth retaining. In particular
        // each 8x MSAA surface otherwise scales with the full window area.
        _mesh.Stream.ReleaseOutputs();
        _meshHistory.Add(_mesh);
        while (_meshHistory.Count > 7 || _meshHistory.Sum(entry => entry.Size) > MeshHistoryBudget)
        {
            _meshHistory[0].Stream!.Dispose();
            _meshHistory.RemoveAt(0);
        }
    }

    private bool TryReuseMesh(VectorScene scene, MeshKey key)
    {
        for (var slot = _meshHistory.Count; slot >= 0; slot--)
        {
            var current = slot == _meshHistory.Count;
            var candidate = current ? _mesh : _meshHistory[slot];
            if (candidate.Description is null || candidate.Precision != key.PrecisionZoom
                || !CollectionsMarshal.AsSpan(_meshDescription).SequenceEqual(candidate.Description)
                || !CollectionsMarshal.AsSpan(_meshFilters).SequenceEqual(candidate.Filters)) continue;
            // A paint can change independently of a pose, even when returning
            // to a frame whose last preview translated both gradient endpoints.
            if (!GradientsMatch(candidate, scene)) continue;
            _meshChanges.Clear();
            for (int i = 0; i < scene.ObjectCount; i++)
                if (candidate.CurrentPose[i] != new Vector3(scene.X[i], scene.Y[i], scene.Angle[i]))
                    _meshChanges.Add(i);

            var previous = _mesh;
            _mesh = candidate;
            try
            {
                if (_poseChanged.Length < scene.ObjectCount) _poseChanged = new bool[scene.ObjectCount];
                if (_meshChanges.Count != 0 && !UpdateMeshPose(scene, CollectionsMarshal.AsSpan(_meshChanges)))
                    continue;
            }
            catch
            {
                if (!current)
                {
                    _meshHistory.RemoveAt(slot);
                    candidate.Stream?.Dispose();
                }
                throw;
            }
            finally { _mesh = previous; }
            if (!current)
            {
                _meshHistory.RemoveAt(slot);
                _mesh = previous;
                ArchiveMesh();
                _mesh = candidate;
                MeshHistoryHits++;
            }
            _meshKey = key;
            MeshRebindings++;
            return true;
        }
        return false;
    }

    private static bool GradientsMatch(MeshData mesh, VectorScene scene)
    {
        foreach (var (index, endpoints) in mesh.GradientEndpoints)
            if (!GradientMatches(mesh, scene, index, endpoints)) return false;
        return true;
    }

    private static bool GradientMatches(MeshData mesh, VectorScene scene, int i, Vector4 endpoints)
    {
        var original = mesh.BasePose[i];
        var delta = new Vector2(scene.X[i] - original.X, scene.Y[i] - original.Y);
        return scene.Angle[i] == original.Z
            && new Vector2(endpoints.X, endpoints.Y) + delta == ToVector(scene.GetGradientStart(i))
            && new Vector2(endpoints.Z, endpoints.W) + delta == ToVector(scene.GetGradientEnd(i));
    }

    private bool DescribeMesh(StageControl stage, VectorScene scene, IReadOnlyList<int>[] tree,
        IReadOnlyDictionary<int, (int Start, int Count)> ranges, SceneCompositionMaskPlan? plan,
        SceneRenderOrderBuffer order)
    {
        var words = _meshDescription;
        words.Clear();
        _meshFilters.Clear();
        words.Add(scene.ObjectCount);
        words.Add(scene.LayerCount);
        words.Add(ranges.Count);
        foreach (var (layer, range) in ranges)
        {
            words.Add(layer);
            words.Add(range.Start);
            words.Add(range.Count);
        }
        AppendMap(plan?.ContentsByMaskLayer);
        AppendMap(plan?.ClipsByLayer);
        AppendMap(plan?.ContainersByLayer);
        for (int layer = 0; layer < tree.Length; layer++)
        {
            AppendSequence(tree[layer]);
            if (layer == scene.LayerCount) continue;
            words.Add((int)scene.GetLayerKind(layer));
            words.Add((int)scene.LayerBlendModes[layer]);
            words.Add(scene.LayerVisible[layer] ? 1 : 0);
            words.Add(scene.ShouldRenderLayerContent(layer) ? 1 : 0);
            var outline = scene.GetEffectiveLayerOutlineColor(layer);
            words.Add(outline.IsEmpty ? 0 : 1);
            words.Add(outline.ToArgb());
            var filters = scene.GetLayerSymbolFilters(layer);
            words.Add(filters.HasEnabled ? 1 : 0);
            if (filters.HasEnabled) _meshFilters.Add(filters);
            AppendSequence(order.GetLayerObjects(layer));
        }
        // Poses are validated separately. Include mask sources and off-screen
        // objects, even when they have no visible paint in the current viewport.
        for (int i = 0; i < scene.ObjectCount; i++)
        {
            if (stage.IsObjectHiddenForRendering(scene, i) || scene.GetHiddenBoundaryStrokeParts(i) is { Count: > 0 })
                return false;
            words.Add(scene.ObjectLayer[i]);
            words.Add(scene.IsObjectActive(i, stage.Frame) ? 1 : 0);
            // Bitmap roots have a live draw in the ordered stream. Their pixels
            // never enter the mesh. A mask source can affect compiled geometry.
            words.Add((int)scene.ShapeKind[i]);
            if (scene.ShapeKind[i] == ShapeKind.Bitmap)
            {
                var layer = scene.ObjectLayer[i];
                if (scene.GetLayerKind(layer) == DrawingLayerKind.Mask
                    || plan?.ContentsByMaskLayer.Values.Any(layers => layers.Contains(layer)) == true)
                    return false;
                continue;
            }
            words.Add(scene.IsPathOpen(i) ? 1 : 0);
            words.Add(scene.GradientEndArgb[i]);
            if (!VectorLayerCache.AppendPaint(words, scene, i, includeEndpoints: false)
                || !VectorLayerCache.AppendObject(words, scene, i, MeshDescriptionLimit,
                    allowPolygons: true, includePose: false)) return false;
            if (scene.ShapeKind[i] == ShapeKind.Freeform && scene.TryGetFreehandLocalPoints(i, out var points))
            {
                if (points.Length == 0) return false;
                words.Add(BitConverter.SingleToInt32Bits(points[0].X));
                words.Add(BitConverter.SingleToInt32Bits(points[0].Y));
            }
        }
        return words.Count <= MeshDescriptionLimit;

        void AppendSequence(IReadOnlyList<int> values)
        {
            words.Add(values.Count);
            for (int j = 0; j < values.Count; j++) words.Add(values[j]);
        }

        void AppendMap(IReadOnlyDictionary<int, IReadOnlyList<int>>? map)
        {
            words.Add(map?.Count ?? 0);
            if (map is null) return;
            foreach (var (layer, values) in map)
            {
                words.Add(layer);
                AppendSequence(values);
            }
        }
    }
}
