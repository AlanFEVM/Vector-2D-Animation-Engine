using System.Numerics;
using System.Runtime.InteropServices;
using Vector2D.RenderCore;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    private readonly record struct MeshKey(VectorScene Scene, int Frame, long Geometry, long Content,
        long Summary, long Layers, long Presentation, float PrecisionZoom, SceneCompositionMaskPlan? Masks,
        IReadOnlyDictionary<int, (int Start, int Count)> Ranges, RectangleF Coverage);
    private sealed record MeshRun(int First, int Count, MeshGroup[] Groups, SymbolFilters Filter, Vector4 Bounds,
        int OutlineLayer = -1, int LiveRoot = -1)
    {
        public int Isolation { get; init; } = -1;
        public bool Dodge { get; init; }
        public long PoseRevision;
    }
    private readonly TriangleCache _triangleCache = new();
    private readonly List<int> _localShapeWords = [];
    private MeshData _mesh = new();
    private MeshKey? _meshKey;
    private MeshKey? _rejectedMesh;
    private readonly record struct OversizedMesh(object Binding, DrawingRevision Content, int Frame, float Precision, bool Isolated);
    private readonly List<OversizedMesh> _oversizedMeshes = [];
    private bool _meshFrame;
    private bool _isolatedMeshFrame;
    private int _meshPadding;
    private bool[] _poseChanged = [];
    internal long LocalGeometryBuilds => _triangleCache.Builds;
    internal long LocalGeometryUploadBytes => _triangleCache.GeometryBytesUploaded;
    internal long TriangleCacheHits => _triangleCache.Hits;
    internal long MeshPoseUpdates { get; private set; }
    internal long MeshUploads { get; private set; }
    internal long MeshDraws { get; private set; }
    internal long MeshVertices { get; private set; }
    internal string? MeshFailure { get; private set; }

    // The fixed mesh and filter programs are identical on the preparation STA
    // and the editor. Share only compiled bytes, never devices or COM objects.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Source, string Target), byte[]>
        MeshShaders = new();

    private static byte[] CompileMeshShader(string source, string target) =>
        MeshShaders.GetOrAdd((source, target), static key =>
            StageGpuOpticalShader.CompileComputeShader(key.Source, key.Target));

    private void ClearMesh(bool archive)
    {
        ClearDrawingFrames();
        ClearHostMesh();
        ClearMeshPanSurfaces();
        // In-place symbol switches stay on the same document and device. Keep
        // only bounded geometry pages and exact-content history, never bindings,
        // render targets or a revision key referring to the previous scene.
        if (archive) ArchiveMesh();
        else
        {
            _mesh.Stream?.Dispose();
            _triangleCache.Clear();
            foreach (var frame in _meshHistory) frame.Stream?.Dispose();
            _meshHistory.Clear();
        }
        _mesh = new();
        _meshKey = _rejectedMesh = null;
        _oversizedMeshes.Clear();
        _localShapeWords.Clear();
        _localShapeWords.TrimExcess();
        _meshDescription.Clear();
        _meshDescription.TrimExcess();
        _meshFilters.Clear();
        _meshChanges.Clear();
        _poseChanged = [];
        _meshFrame = false;
        ClearMeshFilters();
    }

    private bool PrepareMesh(StageControl stage, VectorScene scene, IReadOnlyList<int>[] tree,
        IReadOnlyDictionary<int, (int Start, int Count)> ranges, SceneCompositionMaskPlan? plan,
        SymbolFilterPadding padding, bool isolatedEffects)
    {
        using var navigationTrace = NavigationTrace.Measure();
        if (DisableRenderCoreForRegression || !stage.NavigationPreviewEnabled || _gpuDevice is null
            || _target != _gpuDevice.Context || stage.RequiresObjectRendererForDragPreview(scene)
            || scene.ObjectCount > 65000) return false;
        // A single wheel gesture can cross several precision buckets. Compile
        // isolated Flash scenes once at the finest supported curve tolerance.
        float zoom = isolatedEffects ? StageControl.MaximumZoom
            : MathF.Max(8, MathF.Pow(2, MathF.Ceiling(MathF.Log2(stage.Zoom))));
        if (_meshKey is { } current && current.Scene == scene && current.Frame == stage.Frame)
            zoom = MathF.Max(zoom, current.PrecisionZoom);
        // The frozen, unmasked color-only parent may be a whole sprite sheet.
        // Include all objects touching the padded view. A move outside that
        // area must collect again before the next frame, including zoom-out.
        RectangleF coverage = default;
        if (ReferenceEquals(stage, _compositedSymbolReference))
        {
            var visible = stage.VisibleWorldBounds(4);
            var prior = _meshKey is { } active && active.Scene == scene ? active.Coverage
                : _rejectedMesh is { } rejectedKey && rejectedKey.Scene == scene ? rejectedKey.Coverage : default;
            coverage = prior.Contains(visible) ? prior : stage.VisibleWorldBounds(96);
        }
        var key = new MeshKey(scene, stage.Frame, scene.GeometryRevision, scene.ActiveContentRevision,
            scene.SummaryRevision, scene.LayerPresentationRevision, stage.PlanarContentRevision, zoom, plan, ranges, coverage);
        if (_rejectedMesh == key) return false;
        // A geometry eviction followed by a pixel hit may bind a new
        // VectorScene for the same immutable drawing. Do not retry an
        // over-budget tessellation on its first subsequent pan. Only record
        // the deterministic builder limit, never device or allocation errors.
        OversizedMesh? admission = stage.CachedDrawingFrame is ({ } binding, var frame) && frame == stage.Frame
            && ReferenceEquals(stage.UnderlayScene, scene) && ReferenceEquals(stage.SceneCompositionResultScene, scene)
            && !stage.VectorTransformPreviewActive && !stage.PlaybackActive
            ? new(binding, new(scene), frame, zoom, isolatedEffects) : null;
        if (admission is { } candidate && _oversizedMeshes.Contains(candidate)) return false;
        var required = Math.Max(Math.Max(padding.Left, padding.Top), Math.Max(padding.Right, padding.Bottom));
        _meshPadding = (required + 63) & ~63;
        if ((stage.Width + _meshPadding * 2L) * (stage.Height + _meshPadding * 2L) > 5000000) return false;
        if (_meshKey is { } old && old != key && old with { Geometry = key.Geometry, Presentation = key.Presentation } == key
            && UpdateMeshPose(scene, old.Geometry))
        {
            _meshKey = key;
            ClearMeshPanPartition(host: false);
        }
        if (_meshKey != key)
        {
            // The preview timer outlives pointer capture. Defer tessellation only
            // during the gesture: drawing the committed frame with vector brushes
            // until idle changes translucent gradients even on untouched objects.
            bool deferBuild = stage.VectorTransformPreviewActive && stage.Capture;
            if (deferBuild && _mesh.Description == null && _meshHistory.Count == 0)
                return false;
            var host = stage.Scene;
            try
            {
                stage.Scene = scene;
                var order = new SceneRenderOrderBuffer();
                order.Collect(scene, coverage.IsEmpty ? new RectangleF(-1e12f, -1e12f, 2e12f, 2e12f) : coverage, stage.Frame);
                bool reusable = coverage.IsEmpty && DescribeMesh(stage, scene, tree, ranges, plan, order);
                if (reusable && TryReuseMesh(scene, key))
                {
                    ClearMeshPanSurfaces();
                    MeshFailure = null;
                    MeshVertices = _mesh.Vertices;
                }
                else
                {
                    if (deferBuild) return false;
                    ClearMeshPanSurfaces();
                    ArchiveMesh();
                    _meshKey = null;
                    _mesh = new MeshData
                    {
                        Precision = zoom,
                        Description = reusable ? _meshDescription.ToArray() : null,
                        Filters = reusable ? _meshFilters.ToArray() : [],
                        BasePose = new Vector3[scene.ObjectCount],
                        Poses = new Vector4[scene.ObjectCount]
                    };
                    _poseChanged = new bool[scene.ObjectCount];
                    for (int i = 0; i < scene.ObjectCount; ++i)
                        _mesh.BasePose[i] = new(scene.X[i], scene.Y[i], scene.Angle[i]);
                    _mesh.CurrentPose = (Vector3[])_mesh.BasePose.Clone();
                    _mesh.Stream = new(_gpuDevice.Device, _gpuDevice.ImmediateContext, _gpuDevice.Context,
                        CompileMeshShader);
                    using var builder = new TriangleBuilder(_triangleCache, _mesh.Stream);
                    using var masks = plan is null ? null : new CompositionMaskGeometries(this, stage, scene, plan);
                    if (masks != null)
                        foreach (var (mask, sources) in plan!.ContentsByMaskLayer)
                        {
                            var layers = sources.ToHashSet();
                            foreach (var (layer, clips) in plan.ClipsByLayer)
                                if (clips.Contains(mask)) IncludeSubtree(layer);
                            _mesh.ClipGroups.Add(layers.SelectMany(masks.ActiveObjects).ToArray());

                            void IncludeSubtree(int layer)
                            {
                                layers.Add(layer);
                                foreach (int child in tree[layer]) IncludeSubtree(child);
                            }
                        }
                    float tolerance = .15f / (VectorUnits.PixelsPerUnit * zoom);
                    var shapes = PrepareMeshShapes(scene, order, tree, masks, tolerance);
                    foreach (var range in ranges.Values)
                        _mesh.Runs[range] = CompileMeshRange(stage, scene, order, tree, masks, range, builder,
                            tolerance, shapes: shapes);
                    builder.Upload(_mesh.Stream);
                    MeshVertices = _mesh.Vertices = builder.VertexCount;
                    MeshUploads++;
                    MeshFailure = null;
                    _meshKey = key;
                }
            }
            catch (Exception ex)
            {
                _mesh.Stream?.Dispose();
                _mesh = new();
                _meshKey = null;
                MeshFailure = ex.Message;
                _rejectedMesh = key;
                if (ex is TriangleBuilder.MeshBudgetExceededException && admission is { } rejected)
                {
                    if (_oversizedMeshes.Count == 8) _oversizedMeshes.RemoveAt(0);
                    _oversizedMeshes.Add(rejected);
                }
                AppLog.Warn("Vector mesh preparation declined: " + ex.Message);
                return false;
            }
            finally { stage.Scene = host; }
        }
        _meshFrame = true;
        _isolatedMeshFrame = isolatedEffects;
        PrepareHostMesh(stage, zoom);
        _vectorTree = tree;
        _vectorMargin = 0;
        _collectedVectorState = default;
        _underlayRenderOrder.Collect(scene, stage.VisibleWorldBounds(_meshPadding), stage.Frame);
        return true;
    }

    private static Vector4 TransformMeshBounds(Vector4 b, Vector4 pose)
    {
        var rotation = new Vector2(1 + pose.X, pose.Y);
        var center = new Vector2(b.X + b.Z, b.Y + b.W) * .5f;
        var extent = new Vector2(b.Z - b.X, b.W - b.Y) * .5f;
        var perpendicular = new Vector2(-rotation.Y, rotation.X);
        center = center.X * rotation + center.Y * perpendicular + new Vector2(pose.Z, pose.W);
        extent = extent.X * Vector2.Abs(rotation) + extent.Y * Vector2.Abs(perpendicular);
        return new Vector4(center - extent, center.X + extent.X, center.Y + extent.Y);
    }

    private bool UpdateMeshPose(VectorScene scene, long revision)
    {
        return UpdateMeshPose(scene, scene.RigidPreviewChangesSince(revision));
    }

    private bool UpdateMeshPose(VectorScene scene, ReadOnlySpan<int> changed)
    {
        if (changed.IsEmpty || _mesh.BasePose.Length != scene.ObjectCount) return false;
        Array.Clear(_poseChanged);
        foreach (var i in changed)
        {
            // Gradient coordinates in the shader are pre-pose world coordinates.
            // They stay valid exactly when both endpoints translate with the path.
            if (_mesh.GradientEndpoints.TryGetValue(i, out var endpoints)
                && !GradientMatches(_mesh, scene, i, endpoints)) return false;
            _poseChanged[i] = true;
        }
        // Clipping commutes with a shared rigid transform only. Validate every
        // active source and target, including objects currently outside the view.
        foreach (var group in _mesh.ClipGroups)
        {
            if (group.Length == 0) continue;
            int first = group[0];
            var pivot = _mesh.BasePose[first];
            var angle = scene.Angle[first] - pivot.Z;
            var (sin, cos) = MathF.SinCos(angle);
            foreach (var i in group)
            {
                if (_poseChanged[i] != _poseChanged[first]) return false;
                if (!_poseChanged[i]) continue;
                var offset = _mesh.BasePose[i] - pivot;
                if (MathF.Abs(scene.Angle[i] - _mesh.BasePose[i].Z - angle) > 1e-6f
                    || MathF.Abs(scene.X[i] - scene.X[first] - (offset.X * cos - offset.Y * sin)) > .005f
                    || MathF.Abs(scene.Y[i] - scene.Y[first] - (offset.X * sin + offset.Y * cos)) > .005f)
                    return false;
            }
        }
        foreach (var i in changed)
        {
            var original = _mesh.BasePose[i];
            var (s, c) = MathF.SinCos(scene.Angle[i] - original.Z);
            _mesh.Poses[i] = new(c - 1, s, scene.X[i] - (c * original.X - s * original.Y),
                scene.Y[i] - (s * original.X + c * original.Y));
        }
        // The color pass clips its final quad. Its original bounds must follow
        // the same rigid pose as the source triangles, even after many rotations.
        if (_mesh.ColorGroups.Count != 0)
            foreach (var runs in _mesh.Runs.Values)
                foreach (var run in runs)
                    for (int i = 0; i < run.Groups.Length; ++i)
                    {
                        var group = run.Groups[i];
                        if (!_mesh.ColorGroups.TryGetValue(group.Start, out var source)
                            || !_poseChanged[source.Anchor]) continue;
                        run.Groups[i] = group with { Bounds = TransformMeshBounds(source.Bounds, _mesh.Poses[source.Anchor]) };
                    }
        _mesh.Stream!.UpdatePoses(_mesh.Poses);
        // ClipGroups above require all members of a filter to move together.
        // Editing an unrelated object must leave the other rasters usable.
        if (_mesh.FilterAnchors.Count > 0)
            foreach (var runs in _mesh.Runs.Values)
                foreach (var run in runs)
                    if (run.Filter.HasEnabled && _poseChanged[_mesh.FilterAnchors[run.First]]) run.PoseRevision++;
        foreach (int i in changed)
            _mesh.CurrentPose[i] = new(scene.X[i], scene.Y[i], scene.Angle[i]);
        MeshPoseUpdates++;
        return true;
    }

    private List<MeshRun> CompileMeshRange(StageControl stage, VectorScene scene, SceneRenderOrderBuffer order,
        IReadOnlyList<int>[] tree, CompositionMaskGeometries? masks, (int Start, int Count) range,
        TriangleBuilder builder, float tolerance, bool host = false,
        Dictionary<TriangleCache.Key, MeshShape>? shapes = null)
    {
        var output = new List<MeshRun>();
        var groups = new List<MeshGroup>();
        HashSet<int>? groupObjects = null;
        int start = builder.Count;
        var roots = tree[scene.LayerCount];
        if (!Matrix3x2.Invert(WorldToScreenTransform(stage), out var fromScreen))
            throw new InvalidDataException("Invalid mesh camera.");
        bool live = !host && HasLiveBlendGroup(scene);
        bool isolatedEffects = !host && !live && _isolatedEffectRoots.Count != 0;
        bool ringSource = false;
        for (int k = roots.Count - 1; k >= 0; k--)
        {
            int root = roots[k];
            if (root < range.Start || root >= range.Start + range.Count || !scene.LayerVisible[root]) continue;
            // Ordinary top-level bitmaps can be drawn in painter order between mesh runs.
            if (!host && (live && _isolatedEffectRoots.Contains(root)
                || order.GetLayerObjects(root).Any(i => scene.ShapeKind[i] == ShapeKind.Bitmap)))
            {
                Flush(default);
                output.Add(new(0, 0, [], default, default, LiveRoot: root));
                continue;
            }
            if (!host && _isolatedEffectRoots.Contains(root))
            {
                Flush(default);
                // Keep the backdrop private to this folder. Adjacent ordinary
                // children form one span, split only at an actual effect.
                var children = tree[root];
                groupObjects = [];
                for (int j = children.Count - 1; j >= 0; --j)
                {
                    int child = children[j];
                    if (!scene.LayerVisible[child]) continue;
                    var effect = scene.GetLayerSymbolFilters(child);
                    if (effect.HasEnabled) FlushIsolated(root, default, false);
                    ringSource = true;
                    Append(child, null);
                    ringSource = false;
                    if (effect.HasEnabled)
                        FlushIsolated(root, effect, scene.LayerBlendModes[child] == LayerBlendMode.LinearDodge);
                }
                FlushIsolated(root, default, false);
                groupObjects = null;
                continue;
            }
            var filters = scene.GetLayerSymbolFilters(root);
            if (!filters.HasEnabled && scene.ShouldRenderLayerContent(root)
                && !scene.GetEffectiveLayerOutlineColor(root).IsEmpty
                && masks?.HasClip(root) != true)
            {
                Flush(default);
                output.Add(new(0, 0, [], default, default, root));
                continue;
            }
            bool spatial = SpatialFilter(filters);
            if (spatial)
            {
                if (!CanDrawMeshFilter(filters)) throw new NotSupportedException("Spatial filter chain.");
                Flush(default);
            }
            var first = builder.Count;
            groupObjects = !host && (spatial || filters.ColorTransform is { Enabled: true }) ? [] : null;
            ringSource = isolatedEffects && spatial;
            Append(root, null);
            if (spatial)
            {
                if (!host && builder.Count > first)
                {
                    var members = groupObjects!.ToArray();
                    _mesh.ClipGroups.Add(members);
                    _mesh.FilterAnchors.Add(first, members[0]);
                }
                Flush(filters);
            }
            else if (builder.Count > first && filters.ColorTransform is { Enabled: true } color)
            {
                var bounds = builder.Bounds(first);
                if (!host)
                {
                    var members = groupObjects!.ToArray();
                    _mesh.ClipGroups.Add(members);
                    _mesh.ColorGroups.Add(first, (members[0], bounds));
                }
                groups.Add(new(first, builder.Count - first,
                    new(color.RedMultiplier, color.GreenMultiplier, color.BlueMultiplier, color.AlphaMultiplier ?? 1),
                    new(color.RedOffset, color.GreenOffset, color.BlueOffset), bounds));
            }
        }
        Flush(default);
        return output;

        void FlushIsolated(int root, SymbolFilters filter, bool dodge)
        {
            if (start == builder.Count) return;
            var members = groupObjects!.ToArray();
            _mesh.ClipGroups.Add(members);
            _mesh.FilterAnchors.Add(start, members[0]);
            output.Add(new(start, builder.Count - start, [], filter, builder.Bounds(start))
                { Isolation = root, Dodge = dodge });
            groupObjects.Clear();
            start = builder.Count;
        }

        void Flush(SymbolFilters filter)
        {
            if (start == builder.Count) return;
            output.Add(new(start, builder.Count - start, groups.ToArray(), filter, builder.Bounds(start)));
            groups.Clear();
            start = builder.Count;
        }

        void Append(int layer, ID2D1Geometry? inherited)
        {
            if (!scene.LayerVisible[layer]) return;
            using var clip = masks?.CreateLayerClip(layer);
            using var worldClip = clip is null ? null : _factory!.CreateTransformedGeometry(clip, fromScreen);
            using var intersection = inherited is null || worldClip is null ? null : Intersect(inherited, worldClip);
            ID2D1Geometry? mask = intersection ?? (ID2D1Geometry?)worldClip ?? inherited;
            if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
            {
                for (int j = tree[layer].Count - 1; j >= 0; --j) Append(tree[layer][j], mask);
                return;
            }
            if (!scene.ShouldRenderLayerContent(layer)) return;
            if (order.GetLayerObjects(layer).Count != 0 && !scene.GetEffectiveLayerOutlineColor(layer).IsEmpty)
                throw new NotSupportedException("Visible layer outline.");
            SceneRenderOrder.DrawObjectPasses(scene, order.GetLayerObjects(layer), 0, null,
                i => Emit(i, false, mask), i => Emit(i, true, mask));
        }

        ID2D1PathGeometry Intersect(ID2D1Geometry a, ID2D1Geometry b)
        {
            var result = _factory!.CreatePathGeometry();
            try
            {
                using var sink = result.Open();
                a.CombineWithGeometry(b, CombineMode.Intersect, tolerance, sink);
                sink.Close();
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        void Emit(int i, bool stroke, ID2D1Geometry? mask)
        {
            groupObjects?.Add(i);
            builder.ObjectId = i;
            if (stage.IsObjectHiddenForRendering(scene, i)) throw new NotSupportedException("Hidden source.");
            var ink = (uint)(stroke ? scene.StrokeArgb[i] : scene.Argb[i]);
            var paint = -1;
            if (!stroke && scene.HasGradient(i))
            {
                if (scene.GetGradientKind(i) is not (GradientKind.Linear or GradientKind.Radial) || scene.HasGradientPath(i))
                    throw new NotSupportedException("Custom gradient.");
                var a = ToVector(scene.GetGradientStart(i));
                var b = ToVector(scene.GetGradientEnd(i));
                if (!host) _mesh.GradientEndpoints[i] = new Vector4(a, b.X, b.Y);
                if (Vector2.DistanceSquared(a, b) < .0001f) ink = (uint)scene.GradientEndArgb[i];
                else
                {
                    var radial = scene.GetGradientKind(i) == GradientKind.Radial;
                    var stops = scene.GetGradientStops(i);
                    paint = builder.AddGradient(a, b, radial, ringSource && radial
                        ? IsolatedGradientStops(stops)
                        : stops.Select(s => new MeshStop(s.Position, (uint)s.Argb)).ToArray());
                }
            }
            if (paint == -1 && ink >> 24 == 0) return;
            var free = scene.ShapeKind[i] == ShapeKind.Freeform;
            var points = free && scene.TryGetFreehandLocalPoints(i, out var local) ? local : null;
            if (free && points is not { Length: > 0 }) throw new NotSupportedException($"Missing stroke {i}.");
            bool dot = points is { Length: 1 };
            var transform = Matrix3x2.CreateRotation(scene.Angle[i]) * Matrix3x2.CreateTranslation(scene.X[i], scene.Y[i]);
            TriangleCache.Key? missing = null;
            if (mask is null && !dot && (!stroke || scene.GetHiddenBoundaryStrokeParts(i) is not { Count: > 0 })
                && LocalShapeKey.Describe(_localShapeWords, scene, i, stroke, tolerance, stroke ? 0 : FillEdgeCoverageWidthPixels)
                && builder.TryPlace(CollectionsMarshal.AsSpan(_localShapeWords), transform, ink, paint, out missing))
                return;
            if (missing is not null && shapes is not null
                && shapes.Remove(missing, out var prepared) && prepared.Triangles is { } triangles)
            {
                if (stroke && prepared is MeshStroke)
                {
                    builder.Stroke(triangles, transform, ink, paint, missing);
                    PreparedStrokeCount++;
                    return;
                }
                if (!stroke && prepared is MeshFill { Edges: { } edges })
                {
                    builder.Fill(edges, triangles, transform, ink, paint, FillEdgeCoverageWidthPixels, missing);
                    PreparedFillCount++;
                    return;
                }
            }

            using ID2D1Geometry? dotPath = dot ? Dot(ToVector(points![0]), scene.Stroke[i] * .5f,
                scene.GetSvgStrokeStyle(i) is { Cap: SvgNativeCap.Square }) : null;
            using var freehand = free && !dot ? FreehandGeometry(scene, i, points!) : default;
            ID2D1Geometry? path = dotPath ?? (free ? freehand.Geometry
                : (stroke ? ObjectStrokePathGeometry(scene, i) : null) ?? ObjectPathGeometry(scene, i));
            if (path is null) throw new NotSupportedException($"Degenerate path {i}.");
            if (mask is null && stroke && !dot)
            {
                var style = free || scene.GetSvgStrokeStyle(i) != null ? SvgStrokeStyle(scene, i) : null;
                builder.Stroke(_factory!, path, transform, ink, paint, tolerance, scene.Stroke[i], style, missing);
                return;
            }
            using var outline = stroke && !dot ? _factory!.CreatePathGeometry() : null;
            if (outline is not null)
            {
                var style = free || scene.GetSvgStrokeStyle(i) != null ? SvgStrokeStyle(scene, i) : null;
                TriangleBuilder.Widen(path, outline, tolerance, scene.Stroke[i], style);
                path = outline;
            }
            using var world = mask is null ? null : _factory!.CreateTransformedGeometry(path, transform);
            using var clipped = world is null ? null : Intersect(world, mask!);
            builder.Fill(clipped ?? path, clipped is null ? transform : Matrix3x2.Identity, ink, paint, tolerance,
                stroke ? 0 : FillEdgeCoverageWidthPixels, missing);
        }

        ID2D1Geometry Dot(Vector2 center, float radius, bool square) => square
            ? _factory!.CreateRectangleGeometry(Rect(center.X - radius, center.Y - radius, 2 * radius, 2 * radius))
            : _factory!.CreateEllipseGeometry(new Ellipse(center, radius, radius));
    }

    private int DrawMeshRange(StageControl stage, (int Start, int Count) range)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var camera = WorldToScreenTransform(stage);
        var runs = _mesh.Runs[range];
        for (int i = 0; i < runs.Count;)
        {
            var run = runs[i];
            if (run.LiveRoot >= 0)
            {
                var scene = stage.Scene;
                var plan = stage.CompositionMasksFor(scene);
                DrawComposedVectors(stage, scene, (run.LiveRoot, 1), GetCompositionMasks(stage, scene, plan), plan, run.LiveRoot);
                i++;
                continue;
            }
            if (run.OutlineLayer >= 0)
            {
                DrawLayerObjectsUnmasked(stage, stage.Scene, run.OutlineLayer,
                    _renderOrder.GetLayerObjects(run.OutlineLayer), 0);
                i++;
                continue;
            }
            int start = i++;
            while (i < runs.Count && runs[i].OutlineLayer < 0 && runs[i].LiveRoot < 0) ++i;
            if (!TryDrawMeshPanSurface(stage, camera, runs, start, i, _mesh.Stream!, runs[start].First))
                DrawMeshRuns(stage, camera, runs, start, i, stage.ClientRectangle, _mesh.Stream!);
        }
        int drawn = 0;
        for (int i = range.Start; i < range.Start + range.Count; i++) drawn += _renderOrder.GetLayerObjects(i).Count;
        return drawn;
    }

    private void DrawMeshRuns(StageControl stage, Matrix3x2 camera, List<MeshRun> runs,
        int start, int end, Rectangle viewport, GpuTriangleStream stream)
    {
        using var navigationTrace = NavigationTrace.Measure();
        var context = _gpuDevice!.Context;
        var pad = _meshPadding;
        for (int i = start; i < end; ++i)
        {
            var run = runs[i];
            if (run.Isolation >= 0)
            {
                int first = i;
                while (i + 1 < end && runs[i + 1].Isolation == run.Isolation) ++i;
                DrawIsolatedMesh(stage, camera, runs, first, i + 1, viewport, stream);
                continue;
            }
            var area = viewport;
            if (run.Filter.HasEnabled)
            {
                area.Inflate(pad, pad);
                area.Intersect(MeshRunBounds(run, camera, stage.Zoom));
                if (area.Width <= 0 || area.Height <= 0) continue;
            }
            var local = camera;
            local.Translation -= new Vector2(area.X, area.Y);
            if (run.Filter.HasEnabled && TryReplayMeshFilter(context, run, local, stage.Zoom, area))
            {
                MeshDraws++;
                continue;
            }
            var image = stream.Draw(run.First, run.Count, local,
                area.Width, area.Height, run.Groups, run.Filter.HasEnabled);
            if (run.Filter.HasEnabled) DrawMeshFilter(context, image, run, local, stage.Zoom, area);
            else context.DrawBitmap(image, Rect(0, 0, area.Width, area.Height),
                1, BitmapInterpolationMode.NearestNeighbor, Rect(0, 0, area.Width, area.Height));
            MeshDraws++;
        }
    }
}
