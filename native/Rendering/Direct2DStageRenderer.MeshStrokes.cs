using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vector2D.RenderCore;
using Vortice.Direct2D1;

namespace VectorAnimationEngine;

internal sealed partial class Direct2DStageRenderer
{
    internal long PreparedStrokeCount { get; private set; }
    internal long PreparedFillCount { get; private set; }

    private abstract record MeshShape
    {
        internal TriangleBuilder.IndexedTriangles? Triangles;
    }

    private sealed record MeshStroke(PointF[] Points, PathBezierNode[]? Nodes, float Width,
        SvgNativeStrokeStyle? Pen) : MeshShape;

    private sealed record MeshFill(PointF[][]? Polygons, PathBezierNode[][]? Curves, bool Open) : MeshShape
    {
        internal TriangleBuilder.EdgeContour[]? Edges;
    }

    private static ID2D1PathGeometry? CreateLocalPathGeometry(ID2D1Factory factory, PointF[][]? polygons,
        PathBezierNode[][]? curves, bool open)
    {
        var geometry = factory.CreatePathGeometry();
        try
        {
            bool hasContours;
            using (var sink = geometry.Open())
            {
                sink.SetFillMode(FillMode.Alternate);
                hasContours = curves is not null
                    ? AppendBezierFigures(sink, null, curves, open)
                    : AppendPolygonFigures(sink, null, polygons!);
                sink.Close();
            }
            if (hasContours) return geometry;
            geometry.Dispose();
            return null;
        }
        catch
        {
            geometry.Dispose();
            throw;
        }
    }

    // Keep scene reads, cache lookups, placement and GPU uploads on the render
    // thread. Workers borrow only the immutable local contours until the join.
    private Dictionary<TriangleCache.Key, MeshShape>? PrepareMeshShapes(VectorScene scene,
        SceneRenderOrderBuffer order, IReadOnlyList<int>[] tree, CompositionMaskGeometries? masks,
        float tolerance)
    {
        int workers = ParallelBatch.MaximumWorkerCountFor(6);
        if (workers < 2 || scene.ObjectCount < 512) return null;
        var jobs = new Dictionary<TriangleCache.Key, MeshShape>();
        long keyBudget = 8 * 1024 * 1024;
        // Give expensive widened strokes first use of both shared budgets.
        foreach (int root in tree[scene.LayerCount]) Collect(root, stroke: true);
        foreach (int root in tree[scene.LayerCount]) Collect(root, stroke: false);
        if (jobs.Count < 128) return null;

        // Expensive curves should not all land in the last partition.
        var queue = jobs.OrderByDescending(job => job.Value is MeshStroke)
            .ThenByDescending(job => job.Key.Cost).Select(job => job.Value).ToArray();
        int next = -1;
        int remaining = 24 * 1024 * 1024; // Combined triangle and contour results per build.
        Parallel.For(0, workers, worker =>
        {
            ID2D1StrokeStyle? style = null;
            SvgNativeStrokeStyle? previousPen = null;
            try
            {
                using var factory = D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.SingleThreaded, DebugLevel.None);
                using var sink = new TriangleBuilder.IndexSink();
                using var edges = new TriangleBuilder.EdgeSink();
                while (Volatile.Read(ref remaining) > 0)
                {
                    int index = Interlocked.Increment(ref next);
                    if (index >= queue.Length) break;
                    if (queue[index] is MeshFill fill)
                    {
                        using var path = CreateLocalPathGeometry(factory, fill.Polygons, fill.Curves, fill.Open);
                        if (path is null || !edges.Simplify(path, tolerance)) continue;
                        if (Store(fill, path, edges.CapturedBytes)) fill.Edges = edges.TakeContours();
                        continue;
                    }
                    var stroke = (MeshStroke)queue[index];
                    using var center = CreateFreehandGeometry(factory, stroke.Points, stroke.Nodes);
                    if (style is null || stroke.Pen != previousPen)
                    {
                        style?.Dispose();
                        style = factory.CreateStrokeStyle(stroke.Pen is { } pen
                            ? SvgStrokeProperties(pen) : RoundStrokeProperties(), Array.Empty<float>());
                        previousPen = stroke.Pen;
                    }
                    using var outline = factory.CreatePathGeometry();
                    TriangleBuilder.Widen(center, outline, tolerance, stroke.Width, style);
                    Store(stroke, outline, 0);
                }

                bool Store(MeshShape job, ID2D1Geometry geometry, int edgeBytes)
                {
                    if (!sink.Collect(geometry, tolerance)
                        || Interlocked.Add(ref remaining, -(sink.CapturedBytes + edgeBytes)) < 0)
                        return false;
                    job.Triangles = sink.Copy();
                    return true;
                }
            }
            catch (SharpGenException)
            {
                // A failed worker leaves the unprepared shapes to the serial renderer.
            }
            finally
            {
                style?.Dispose();
            }
        });
        return jobs;

        void Collect(int layer, bool stroke)
        {
            if (keyBudget <= 0 || !scene.LayerVisible[layer] || masks?.HasClip(layer) == true) return;
            if (scene.GetLayerKind(layer) == DrawingLayerKind.Folder)
            {
                foreach (int child in tree[layer]) Collect(child, stroke);
                return;
            }
            if (!scene.ShouldRenderLayerContent(layer)) return;
            foreach (int i in order.GetLayerObjects(layer))
            {
                if (stroke)
                {
                    if (scene.ShapeKind[i] != ShapeKind.Freeform || scene.Stroke[i] <= 0 || scene.StrokeArgb[i] >>> 24 == 0
                        || scene.GetHiddenBoundaryStrokeParts(i) is { Count: > 0 }) continue;
                }
                else if (scene.ShapeKind[i] != ShapeKind.Path || scene.Argb[i] >>> 24 == 0 && !scene.HasGradient(i))
                    continue;
                if (!LocalShapeKey.Describe(_localShapeWords, scene, i, stroke, tolerance,
                    stroke ? 0 : FillEdgeCoverageWidthPixels)) continue;
                var words = CollectionsMarshal.AsSpan(_localShapeWords);
                if (_triangleCache.Contains(words)) continue;
                var key = new TriangleCache.Key(words);
                if (jobs.ContainsKey(key)) continue;
                keyBudget -= key.Cost;
                if (keyBudget < 0) return;
                if (stroke)
                {
                    if (!scene.TryGetFreehandLocalPoints(i, out var points) || points.Length < 2) continue;
                    var pen = scene.GetSvgStrokeStyle(i);
                    var nodes = pen.HasValue && scene.TryGetFreehandBezierLocalNodes(i, out var curve) ? curve : null;
                    jobs.Add(key, new MeshStroke(points, nodes, scene.Stroke[i], pen));
                }
                else if (scene.TryGetPathBezierLocalContours(i, out var curves))
                    jobs.Add(key, new MeshFill(null, curves, scene.IsPathOpen(i)));
                else if (scene.TryGetPathLocalContours(i, out var polygons))
                    jobs.Add(key, new MeshFill(polygons, null, scene.IsPathOpen(i)));
            }
        }
    }
}
