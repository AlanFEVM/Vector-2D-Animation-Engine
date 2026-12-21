using System.Numerics;

namespace VectorAnimationEngine;

internal sealed record SurfaceProjection(float Width, float Height, float CellSize, float[] Heights,
    (float Left, float Right, float Top)[] Contacts, RectangleF[] Bands);

internal sealed partial class StageControl
{
    private SurfaceProfile? _surfaceProfile;

    internal SurfaceProjection? EnvironmentSurface(SceneShotSettings? shot,
        IReadOnlyDictionary<string, Matrix4x4>? transforms = null, RectangleF? visibleWorld = null,
        SizeF? outputSize = null)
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
            if (visibleWorld is { } visible) view = visible;
            else
            {
                var frame = camera.ResolveWorldFrame(view.Width, view.Height);
                view = new RectangleF(frame.Center.X - frame.HalfWidth, frame.Center.Y - frame.HalfHeight,
                    frame.HalfWidth * 2, frame.HalfHeight * 2);
            }
            if (camera.Kind != SceneShotCameraKind.TwoD || camera.RotationDegrees != 0 || scene?.BlockGrid is null)
            {
                // A rotated frame's world bounds are wider than its image. Size rain in output space.
                if (!effect.UsesTextures) return null;
                var size = SceneEnvironmentPainter.ReferenceSize(outputSize ?? view.Size);
                return new(size.Width, size.Height, 0, [], [], []);
            }
        }
        if (scene?.BlockGrid is not { } grid) return null;
        // Match SceneCompositionBuilder when a preview or export holds the scene's final frame.
        var localFrame = Math.Clamp(Frame, 0, Math.Max(0, scene.FrameCount - 1));
        if (_surfaceProfile is null || !_surfaceProfile.Matches(grid, effect))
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
            _surfaceProfile = new SurfaceProfile(grid, effect, blocks);
        }
        return _surfaceProfile.Project(scene, localFrame, view, transforms);
    }

    private sealed class SurfaceProfile
    {
        private readonly SceneBlockGrid _grid;
        private readonly long _surfaceRevision;
        private readonly long _placementRevision;
        private readonly SurfaceEffect _effect;
        private readonly IReadOnlyList<BlockGridMaterial> _palette;
        private readonly bool[] _blocks;
        private readonly Dictionary<string, LayerSurface> _layers = new(StringComparer.Ordinal);
        private readonly List<(float Left, float Right, float Top)> _contacts = [];
        private readonly List<(float Left, float Right, float Top, float Bottom)> _bands = [];
        private readonly List<(float X, Column Column, bool Entering)> _edges = [];
        private readonly List<Column> _active = [];
        private readonly List<(float Y, int Depth, bool Top, int Opens)> _rows = [];
        private readonly List<int> _solids = [];
        private RectangleF _view;
        private SurfaceProjection? _projection;

        private sealed class LayerSurface
        {
            internal Column[] Base = [];
            internal Column[] Keyed = [];
            internal SceneBlockCel? Cel;
            internal bool Visible;
            internal Matrix4x4 Transform;
        }

        private sealed class Column(float left)
        {
            internal readonly List<(float Top, float Bottom, int Front, int Opens)> Runs = [];
            internal readonly float Left = left;
            internal float ScaleY;
            internal float OffsetY;
        }

        // All depths on one layer share a transform. At each row only the nearest
        // solid can occlude rain, but every depth still has its own exposed top.
        private sealed class ColumnBuilder
        {
            private readonly Dictionary<int, int> _frontByRow = [];
            private readonly Dictionary<int, int> _topByDepth = [];

            internal void Add(SceneBlockGrid.Cell cell)
            {
                if (cell.Depth < _frontByRow.GetValueOrDefault(cell.Y, int.MaxValue))
                    _frontByRow[cell.Y] = cell.Depth;
                if (cell.Y < _topByDepth.GetValueOrDefault(cell.Depth, int.MaxValue))
                    _topByDepth[cell.Depth] = cell.Y;
            }

            internal Column Finish(SceneBlockGrid grid, int x)
            {
                var exposed = new Dictionary<int, int>();
                foreach (var (depth, row) in _topByDepth)
                    exposed[row] = Math.Min(depth, exposed.GetValueOrDefault(row, int.MaxValue));
                var column = new Column(grid.ArtworkCenter(new(x, 0, _frontByRow.First().Value)).X - grid.CellSize / 2);
                var runs = column.Runs;
                foreach (var row in _frontByRow.Keys.Order())
                {
                    var front = _frontByRow[row];
                    var center = grid.ArtworkCenter(new(x, row, front));
                    var top = center.Y - grid.CellSize / 2;
                    var opens = exposed.GetValueOrDefault(row, int.MaxValue);
                    if (runs.Count > 0 && runs[^1].Front == front && runs[^1].Bottom == top && opens == int.MaxValue)
                        runs[^1] = (runs[^1].Top, top + grid.CellSize, front, runs[^1].Opens);
                    else runs.Add((top, top + grid.CellSize, front, opens));
                }
                return column;
            }
        }

        private static (bool Visible, SceneBlockCel? Cel) LayerAt(SceneDefinition scene, string id, int frame)
        {
            if (!scene.IsLayerVisible(id)) return (false, null);
            var track = scene.DrawingScene.Timeline.FindTrackByTargetId(id);
            if (track is null) return (true, null);
            var exposure = track.EvaluateExposure(frame);
            var cel = track.KeyframeAt(exposure.SourceKeyframeFrame)?.BlockCel;
            return (cel is not null || frame == 0 || exposure.HasContent, cel);
        }

        internal bool Matches(SceneBlockGrid grid, SurfaceEffect effect) =>
            grid == _grid && grid.SurfaceRevision == _surfaceRevision && grid.PlacementRevision == _placementRevision
            && ReferenceEquals(grid.Palette, _palette) && effect == _effect;

        internal SurfaceProfile(SceneBlockGrid grid, SurfaceEffect effect, bool[] blocks)
        {
            _grid = grid;
            _surfaceRevision = grid.SurfaceRevision;
            _placementRevision = grid.PlacementRevision;
            _palette = grid.Palette;
            _effect = effect;
            _blocks = blocks;
            var builders = grid.Layers.Values.Distinct(StringComparer.Ordinal)
                .ToDictionary(id => id, _ => new Dictionary<int, ColumnBuilder>(), StringComparer.Ordinal);
            foreach (var (cell, material) in grid.Cells())
                AddBlock(builders[grid.Layers[cell.Depth]], cell, material);
            foreach (var (id, columns) in builders)
                _layers.Add(id, new LayerSurface { Base = Finish(columns) });
        }

        private Column[] Finish(Dictionary<int, ColumnBuilder> columns) =>
            columns.Select(pair => pair.Value.Finish(_grid, pair.Key)).ToArray();

        private void AddBlock(Dictionary<int, ColumnBuilder> columns, SceneBlockGrid.Cell cell, int material)
        {
            if (!_blocks[material] || _grid.IsDepthHidden(cell)) return;
            if (!columns.TryGetValue(cell.X, out var column)) columns.Add(cell.X, column = new ColumnBuilder());
            column.Add(cell);
        }

        private void UpdateStrips(SceneDefinition scene, int frame, IReadOnlyDictionary<string, Matrix4x4>? transforms)
        {
            var changed = _bands.Count == 0;
            foreach (var (id, layer) in _layers)
            {
                var (visible, cel) = LayerAt(scene, id, frame);
                var transform = transforms?.GetValueOrDefault(id, Matrix4x4.Identity) ?? Matrix4x4.Identity;
                if (layer.Visible == visible && ReferenceEquals(layer.Cel, cel) && layer.Transform == transform) continue;
                if (!ReferenceEquals(layer.Cel, cel))
                {
                    // Retain at most one override per layer. Seeking through a long shot
                    // never accumulates a copy of the terrain for each exposure.
                    if (cel is null) layer.Keyed = [];
                    else
                    {
                        var columns = new Dictionary<int, ColumnBuilder>();
                        for (var i = 0; i < cel.Positions.Length; i++)
                            AddBlock(columns, _grid.Decode(cel.Positions[i]), cel.Materials[i]);
                        layer.Keyed = Finish(columns);
                    }
                    layer.Cel = cel;
                }
                layer.Visible = visible;
                layer.Transform = transform;
                changed = true;
            }
            if (!changed) return;
            _projection = null;
            _contacts.Clear();
            _bands.Clear();
            _edges.Clear();
            foreach (var layer in _layers.Values)
            {
                if (!layer.Visible) continue;
                var transform = layer.Transform;
                foreach (var column in layer.Cel is null ? layer.Base : layer.Keyed)
                {
                    column.ScaleY = transform.M22;
                    column.OffsetY = transform.M42;
                    _edges.Add((column.Left * transform.M11 + transform.M41, column, true));
                    _edges.Add(((column.Left + _grid.CellSize) * transform.M11 + transform.M41, column, false));
                }
            }
            _edges.Sort((a, b) => a.X.CompareTo(b.X));
            _active.Clear();
            var start = float.NegativeInfinity;
            foreach (var (x, column, entering) in _edges)
            {
                if (x > start) BuildStrip(start, x);
                if (entering) _active.Add(column);
                else _active.Remove(column);
                start = x;
            }
            _bands.Add((start, float.PositiveInfinity, float.NegativeInfinity, float.PositiveInfinity));
        }

        private void BuildStrip(float left, float right)
        {
            if (_active.Count == 0)
            {
                _bands.Add((left, right, float.NegativeInfinity, float.PositiveInfinity));
                return;
            }
            _rows.Clear();
            foreach (var column in _active)
            {
                foreach (var run in column.Runs)
                {
                    _rows.Add((run.Top * column.ScaleY + column.OffsetY, run.Front, true, run.Opens));
                    _rows.Add((run.Bottom * column.ScaleY + column.OffsetY, run.Front, false, int.MaxValue));
                }
            }
            _rows.Sort((a, b) => b.Y.CompareTo(a.Y));
            _solids.Clear();
            var nearest = int.MaxValue;
            float? bottom = null;
            var index = 0;
            while (index < _rows.Count)
            {
                var y = _rows[index].Y;
                var opens = int.MaxValue;
                var front = int.MaxValue;
                while (index < _rows.Count && _rows[index].Y == y)
                {
                    var edge = _rows[index++];
                    opens = Math.Min(opens, edge.Opens);
                    if (edge.Top)
                    {
                        front = Math.Min(front, edge.Depth);
                        _solids.Remove(edge.Depth);
                    }
                    else _solids.Add(edge.Depth);
                }
                var above = int.MaxValue;
                foreach (var depth in _solids) above = Math.Min(above, depth);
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

        internal SurfaceProjection Project(SceneDefinition scene, int frame, RectangleF view,
            IReadOnlyDictionary<string, Matrix4x4>? transforms)
        {
            UpdateStrips(scene, frame, transforms);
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
