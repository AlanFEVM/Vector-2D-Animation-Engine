using System.Numerics;

namespace VectorAnimationEngine;

internal sealed record SurfaceProjection(float Width, float Height, float CellSize, float[] Heights,
    (float Left, float Right, float Top)[] Contacts, RectangleF[] Bands);

internal sealed partial class StageControl
{
    private SurfaceProfile? _surfaceProfile;

    internal SurfaceProjection? EnvironmentSurface(SceneShotSettings? shot,
        IReadOnlyDictionary<string, Matrix4x4>? transforms = null, RectangleF? visibleWorld = null)
    {
        if (CanvasEnvironment is not { Dimension: EnvironmentDimension.Overworld, Weather: not EnvironmentWeather.Clear }
            || SceneEnvironmentPainter.SurfaceEffect is not { } effect)
        {
            _surfaceProfile = null;
            return null;
        }
        var view = new RectangleF(-CanvasWorldWidth / 2, -CanvasWorldHeight / 2, CanvasWorldWidth, CanvasWorldHeight);
        if (shot is null && !RenderingCanvasOutput && (ReferenceDimension == SceneDimension.ThreeD
            || Reference2DViewDirection != ReferenceViewDirection.Front)) return null;
        var scene = CanvasPresentation?.SurfaceScene ?? _referenceSceneDefinition;
        if (shot is { } camera)
        {
            var frame = camera.ResolveWorldFrame(view.Width, view.Height);
            view = visibleWorld ?? new RectangleF(frame.Center.X - frame.HalfWidth, frame.Center.Y - frame.HalfHeight,
                frame.HalfWidth * 2, frame.HalfHeight * 2);
            if (camera.Kind != SceneShotCameraKind.TwoD || camera.RotationDegrees != 0 || scene?.BlockGrid is null)
            {
                // Without an axis-aligned grid, keep the original screen-space precipitation density.
                if (!effect.UsesTextures) return null;
                var size = SceneEnvironmentPainter.ReferenceSize(view.Size);
                return new(size.Width, size.Height, 0, [], [], []);
            }
        }
        if (scene?.BlockGrid is not { } grid) return null;
        // Match SceneCompositionBuilder when a preview or export holds the scene's final frame.
        var localFrame = Math.Clamp(Frame, 0, Math.Max(0, scene.FrameCount - 1));
        if (_surfaceProfile is null || !_surfaceProfile.Matches(scene, grid, localFrame, effect))
        {
            bool[] blocks;
            try
            {
                blocks = grid.Palette.Select(material => effect.Blocks(material.BlockId ?? material.Name, material.Occludes)).ToArray();
            }
            catch (Exception error)
            {
                SceneEnvironmentPainter.SurfaceEffect = null;
                AppLog.Error("Surface material classification failed", error);
                return null;
            }
            _surfaceProfile = new SurfaceProfile(scene, grid, localFrame, effect, blocks);
        }
        return _surfaceProfile.Project(view, transforms);
    }

    private sealed class SurfaceProfile
    {
        private readonly SceneBlockGrid _grid;
        private readonly long _surfaceRevision;
        private readonly long _placementRevision;
        private readonly SurfaceEffect _effect;
        private readonly Dictionary<string, (bool Visible, SceneBlockCel? Cel)> _layers = new(StringComparer.Ordinal);
        private readonly List<(float Left, float Right, float Top)> _contacts = [];
        private readonly List<(float Left, float Right, float Top, float Bottom)> _bands = [];
        private RectangleF _view;
        private SurfaceProjection? _projection;

        private readonly Dictionary<string, List<Column>> _columns = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Matrix4x4> _transforms = new(StringComparer.Ordinal);
        private sealed record Column(float Left, int Depth, List<(float Top, float Bottom)> Runs);

        private static (bool Visible, SceneBlockCel? Cel) LayerAt(SceneDefinition scene, string id, int frame)
        {
            if (!scene.IsLayerVisible(id)) return (false, null);
            var track = scene.DrawingScene.Timeline.FindTrackByTargetId(id);
            if (track is null) return (true, null);
            var exposure = track.EvaluateExposure(frame);
            var cel = track.KeyframeAt(exposure.SourceKeyframeFrame)?.BlockCel;
            return (cel is not null || frame == 0 || exposure.HasContent, cel);
        }

        internal bool Matches(SceneDefinition scene, SceneBlockGrid grid, int frame, SurfaceEffect effect)
        {
            if (grid != _grid || grid.SurfaceRevision != _surfaceRevision || grid.PlacementRevision != _placementRevision
                || effect != _effect) return false;
            foreach (var (id, state) in _layers)
                if (LayerAt(scene, id, frame) != state) return false;
            return true;
        }

        internal SurfaceProfile(SceneDefinition scene, SceneBlockGrid grid, int frame, SurfaceEffect effect, bool[] blocks)
        {
            _grid = grid;
            _surfaceRevision = grid.SurfaceRevision;
            _placementRevision = grid.PlacementRevision;
            _effect = effect;
            foreach (var id in grid.Layers.Values.Distinct(StringComparer.Ordinal))
                _layers.Add(id, LayerAt(scene, id, frame));
            var columns = new Dictionary<(int Depth, float Left), List<float>>();
            foreach (var (cell, material) in grid.VisibleCellsAtFrame(scene.DrawingScene.Timeline, frame))
            {
                if (!blocks[material] || !_layers[grid.Layers[cell.Depth]].Visible) continue;
                var center = grid.ArtworkCenter(cell);
                var left = center.X - grid.CellSize / 2;
                var top = center.Y - grid.CellSize / 2;
                var key = (cell.Depth, left);
                if (!columns.TryGetValue(key, out var rows)) columns.Add(key, rows = []);
                rows.Add(top);
            }
            // Collapse solid stacks once per edit. Keep gaps for rain behind overhangs.
            foreach (var ((depth, left), rows) in columns)
            {
                var id = grid.Layers[depth];
                if (!_columns.TryGetValue(id, out var layer)) _columns.Add(id, layer = []);
                var column = new Column(left, depth, []);
                layer.Add(column);
                rows.Sort();
                foreach (var top in rows)
                {
                    if (column.Runs.Count > 0 && column.Runs[^1].Bottom == top)
                        column.Runs[^1] = (column.Runs[^1].Top, top + grid.CellSize);
                    else column.Runs.Add((top, top + grid.CellSize));
                }
            }
        }

        private void UpdateStrips(IReadOnlyDictionary<string, Matrix4x4>? transforms)
        {
            var changed = _bands.Count == 0;
            foreach (var id in _columns.Keys)
            {
                var transform = transforms?.GetValueOrDefault(id, Matrix4x4.Identity) ?? Matrix4x4.Identity;
                if (_transforms.TryGetValue(id, out var previous) && previous == transform) continue;
                _transforms[id] = transform;
                changed = true;
            }
            if (!changed) return;
            _projection = null;
            _contacts.Clear();
            _bands.Clear();
            var edges = new List<(float X, Column Column, bool Entering)>();
            foreach (var (id, columns) in _columns)
            {
                var transform = _transforms[id];
                foreach (var column in columns)
                {
                    edges.Add((column.Left * transform.M11 + transform.M41, column, true));
                    edges.Add(((column.Left + _grid.CellSize) * transform.M11 + transform.M41, column, false));
                }
            }
            edges.Sort((a, b) => a.X.CompareTo(b.X));
            var active = new HashSet<Column>();
            var start = float.NegativeInfinity;
            foreach (var (x, column, entering) in edges)
            {
                if (x > start) BuildStrip(start, x, active);
                if (entering) active.Add(column);
                else active.Remove(column);
                start = x;
            }
            _bands.Add((start, float.PositiveInfinity, float.NegativeInfinity, float.PositiveInfinity));
        }

        private void BuildStrip(float left, float right, HashSet<Column> columns)
        {
            if (columns.Count == 0)
            {
                _bands.Add((left, right, float.NegativeInfinity, float.PositiveInfinity));
                return;
            }
            // Going upwards, a depth starts receiving precipitation at its highest blocker.
            // A nearer solid hides that rain only over its own vertical extent.
            var edges = new List<(float Y, int Depth, bool Top, bool Exposed)>();
            foreach (var column in columns)
            {
                var transform = _transforms[_grid.Layers[column.Depth]];
                for (var i = 0; i < column.Runs.Count; i++)
                {
                    var (top, end) = column.Runs[i];
                    edges.Add((top * transform.M22 + transform.M42, column.Depth, true, i == 0));
                    edges.Add((end * transform.M22 + transform.M42, column.Depth, false, false));
                }
            }
            edges.Sort((a, b) => b.Y.CompareTo(a.Y));
            var solids = new SortedSet<int>();
            var nearest = int.MaxValue;
            float? bottom = null;
            var index = 0;
            while (index < edges.Count)
            {
                var y = edges[index].Y;
                var opens = int.MaxValue;
                var front = int.MaxValue;
                while (index < edges.Count && edges[index].Y == y)
                {
                    var edge = edges[index++];
                    if (edge.Exposed) opens = Math.Min(opens, edge.Depth);
                    if (edge.Top)
                    {
                        front = Math.Min(front, edge.Depth);
                        solids.Remove(edge.Depth);
                    }
                    else solids.Add(edge.Depth);
                }
                var above = solids.Count == 0 ? int.MaxValue : solids.Min;
                if (opens <= front && opens < above) _contacts.Add((left, right, y));
                nearest = Math.Min(nearest, opens);
                if (nearest < above) bottom ??= y;
                else if (bottom.HasValue)
                {
                    _bands.Add((left, right, y, bottom.Value));
                    bottom = null;
                }
            }
            if (bottom.HasValue) _bands.Add((left, right, float.NegativeInfinity, bottom.Value));
        }

        internal SurfaceProjection Project(RectangleF view, IReadOnlyDictionary<string, Matrix4x4>? transforms)
        {
            UpdateStrips(transforms);
            if (_projection is not null && view == _view) return _projection;
            var samples = (int)Math.Clamp(MathF.Ceiling(2 * view.Width / _grid.CellSize), 4096, 65536);
            var heights = new float[samples];
            Array.Fill(heights, float.PositiveInfinity);
            var contacts = new List<(float, float, float)>();
            var bands = new List<RectangleF>();
            float X(float x) => VectorUnits.ToPixels(Math.Clamp(x - view.Left, 0, view.Width));
            float Y(float y) => VectorUnits.ToPixels(Math.Clamp(y - view.Top, 0, view.Height));
            foreach (var (left, right, top) in _contacts)
            {
                if (right <= view.Left || left >= view.Right) continue;
                if (top > view.Top && top <= view.Bottom) contacts.Add((X(left), X(right), Y(top)));
                // Retain the normalized silhouette for older modules.
                var start = Math.Clamp((int)MathF.Round((left - view.Left) / view.Width * samples), 0, samples);
                var end = Math.Clamp((int)MathF.Round((right - view.Left) / view.Width * samples), 0, samples);
                var height = (top - view.Top) / view.Height;
                for (var i = start; i < end; i++) heights[i] = Math.Min(heights[i], height);
            }
            foreach (var (left, right, top, bottom) in _bands)
                if (right > view.Left && left < view.Right && bottom > view.Top && top < view.Bottom)
                    bands.Add(RectangleF.FromLTRB(X(left), Y(top), X(right), Y(bottom)));
            _view = view;
            return _projection = new(VectorUnits.ToPixels(view.Width), VectorUnits.ToPixels(view.Height),
                _grid.CellPixels, heights, contacts.ToArray(), bands.ToArray());
        }
    }
}
