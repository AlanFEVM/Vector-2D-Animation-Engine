using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Cell = VectorAnimationEngine.SceneBlockGrid.Cell;

namespace VectorAnimationEngine;

internal readonly record struct MinecraftBlockCamera(Matrix4x4 ViewProjection, Vector3 Eye, Size Viewport)
{
    internal static MinecraftBlockCamera Create(Vector3 size, Size viewport, float yaw, float pitch, float scale, Vector2 pan)
    {
        var center = size * .5f;
        var radius = center.Length();
        var distance = radius * 3.25f;
        var eye = center + Vector3.Transform(Vector3.UnitZ * distance,
            Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateRotationY(yaw));
        var view = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY);
        var width = viewport.Width * scale;
        var height = viewport.Height * scale;
        var near = radius;
        var projection = Matrix4x4.CreatePerspective(width * near / distance, height * near / distance, near, distance + 2 * radius);
        // Pan in screen space so the wheel anchor stays fixed at every depth.
        var offset = Matrix4x4.CreateTranslation(2 * pan.X / width, 2 * pan.Y / height, 0);
        return new(view * projection * offset, eye, viewport);
    }

    internal (Vector3 Origin, Vector3 Direction) Ray(PointF point)
    {
        Matrix4x4.Invert(ViewProjection, out var inverse);
        var clip = new Vector4(2 * point.X / Viewport.Width - 1, 1 - 2 * point.Y / Viewport.Height, 0, 1);
        var near = Vector4.Transform(clip, inverse);
        var world = new Vector3(near.X, near.Y, near.Z) / near.W;
        return (Eye, Vector3.Normalize(world - Eye));
    }
}

internal sealed class MinecraftBlockViewport : Control
{
    private readonly MinecraftChunkSpace _space;
    private readonly Func<string, BitmapImageRaster?> _raster;
    private readonly List<MinecraftBlockVertex> _floor = [];
    private readonly List<MinecraftBlockVertex> _lines = [];
    private long _lastPresent;
    private readonly HashSet<Cell> _stroke = [];
    private SceneBlockGrid _grid;
    private MinecraftBlockGpu? _gpu;
    private MinecraftBlockMesh? _mesh;
    private MinecraftBlockModels? _models;
    private MouseButtons _button;
    private Point _anchor;
    private Point? _pendingHover;
    private bool _panning;
    private float _yaw, _pitch, _zoom;
    private Vector2 _pan;
    private Vector3 _planeNormal, _planeStart, _planeOffset;
    private Cell? _last, _hover, _destination;
    private bool _failed;

    internal event Action<IReadOnlyList<Cell>, bool>? Stroke;
    internal event Action<int>? Sample;
    internal event Action<Cell?, Cell?>? HoverCell;
    internal event Action? OrientationChanged;
    internal event Action<int>? PreviewReady;
    internal event Action? PreviewFailed;
    internal bool Drawing => _button != MouseButtons.None;
    internal Vector3 ChunkSize => _space.Size;
    internal MinecraftBlockCamera OrientationCamera => MinecraftBlockCamera.Create(_space.Size, new(1, 1),
        _yaw, _pitch, _space.Size.Length() * 1.08f, Vector2.Zero);

    internal MinecraftBlockViewport(SceneBlockGrid grid, SceneBlockChunk chunk, Func<string, BitmapImageRaster?> raster)
    {
        _space = MinecraftChunkSpace.For(grid, chunk);
        _grid = grid;
        _raster = raster;
        SetStyle(ControlStyles.Opaque | ControlStyles.ResizeRedraw | ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable, true);
        BackColor = Theme.Field;
        Cursor = Cursors.Cross;
        AccessibleName = UiLocalization.T("3D block building");
        ResetView();
        var size = _space.Size;
        var gridColor = Theme.IsLight ? new Vector4(.08f, .12f, .15f, .3f) : new Vector4(.55f, .65f, .75f, .22f);
        for (var x = 0; x <= size.X; x++)
            Line(_floor, new(x, 0, 0), new(x, 0, size.Z), gridColor);
        for (var z = 0; z <= size.Z; z++)
            Line(_floor, new(0, 0, z), new(size.X, 0, z), gridColor);
    }

    internal void ResetView()
    {
        CancelGesture();
        _yaw = .58f;
        _pitch = .48f;
        _zoom = 1;
        _pan = default;
        OrientationChanged?.Invoke();
        Invalidate();
    }

    internal void SetModels(MinecraftBlockModels? models)
    {
        _models?.Dispose();
        _models = models;
        RefreshGrid(_grid);
    }

    internal void RefreshGrid(SceneBlockGrid grid)
    {
        CancelGesture();
        _grid = grid;
        _mesh?.Dispose();
        _mesh = null;
        Invalidate();
    }

    private float ScalePerPixel => _space.Size.Length() * 1.08f / (_zoom * Math.Max(1, Math.Min(Width, Height)));

    private MinecraftBlockCamera Camera() => MinecraftBlockCamera.Create(_space.Size,
        new(Math.Max(1, Width), Math.Max(1, Height)), _yaw, _pitch, ScalePerPixel, _pan);

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_failed || Width <= 0 || Height <= 0 || IsDisposed) return;
        try
        {
            _gpu ??= new MinecraftBlockGpu(Handle, ClientSize);
            if (_mesh is null)
            {
                _mesh = new MinecraftBlockMesh(_grid, _space, _raster, _models);
                _mesh.Build();
                _mesh.Upload(_gpu);
                PreviewReady?.Invoke(_mesh.FallbackCount);
                if (_pendingHover is { } pointer)
                {
                    _pendingHover = null;
                    UpdateHover(pointer, redraw: false);
                }
            }
            var camera = Camera();
            var lines = _lines;
            lines.Clear();
            if (camera.Eye.Y > 0) lines.AddRange(_floor);
            var floorCount = lines.Count;
            var multiple = _stroke.Count > 1;
            if (multiple)
            {
                var color = _button == MouseButtons.Right ? new Vector4(1, .1f, .05f, 1) : new Vector4(.12f, 1, .45f, 1);
                foreach (var cell in _stroke)
                    Box(lines, _space.Position(cell), color);
            }
            else if ((_hover ?? _destination) is { } target)
            {
                // Lift the outline just clear of coplanar faces while keeping hidden edges occluded.
                Box(lines, _space.Position(target), new(0, 0, 0, .82f), padding: .002f);
            }
            _gpu.Draw(ClientSize, camera.ViewProjection, BackColor, CollectionsMarshal.AsSpan(lines), floorCount, multiple);
            _lastPresent = Stopwatch.GetTimestamp();
        }
        catch (Exception error)
        {
            _failed = true;
            AppLog.Error("3D block preview unavailable.", error);
            BeginInvoke(new Action(() => { if (!IsDisposed) PreviewFailed?.Invoke(); }));
        }
    }

    private void RequestInteractiveFrame()
    {
        Invalidate();
        // WM_PAINT has lower priority than incoming pointer messages. Use the same
        // starvation guard as the Stage while leaving closely spaced moves coalesced.
        if (IsHandleCreated && Visible && !_failed && StageControl.ShouldSynchronouslyPresentInteractiveFrame(
            false, false, _lastPresent != 0, Stopwatch.GetElapsedTime(_lastPresent).TotalMilliseconds))
            Update();
    }

    private static void Line(List<MinecraftBlockVertex> lines, Vector3 a, Vector3 b, Vector4 color)
    {
        lines.Add(new(a, default, color));
        lines.Add(new(b, default, color));
    }

    private static void Box(List<MinecraftBlockVertex> lines, Vector3 p, Vector4 color, float padding = 0)
    {
        p -= new Vector3(padding);
        var side = 1 + 2 * padding;
        for (var i = 0; i < 4; i++)
        {
            var a = (i & 1) * side;
            var b = (i >> 1) * side;
            Line(lines, p + new Vector3(0, a, b), p + new Vector3(side, a, b), color);
            Line(lines, p + new Vector3(a, 0, b), p + new Vector3(a, side, b), color);
            Line(lines, p + new Vector3(a, b, 0), p + new Vector3(a, b, side), color);
        }
    }

    private (Vector3 Normal, Vector3 Point) UpdateHover(Point point, bool redraw = true)
    {
        var (origin, direction) = Camera().Ray(point);
        var hit = _mesh?.Pick(origin, direction);
        var normal = hit?.Normal ?? Vector3.UnitY;
        var target = hit is { } block ? _space.Position(block.Cell) + normal
            : origin.Y > 0 && direction.Y < -.001f ? origin - direction * (origin.Y / direction.Y) : new Vector3(-1);
        if (hit is null) target.Y = 0;
        var cell = _space.At(target);
        Cell? destination = _space.Contains(target) && !_grid.IsDepthHidden(cell) && _grid.Get(cell) < 0 ? cell : null;
        if (hit?.Cell != _hover || destination != _destination)
        {
            _hover = hit?.Cell;
            _destination = destination;
            HoverCell?.Invoke(_hover, destination);
            if (redraw) RequestInteractiveFrame();
        }
        return (normal, hit?.Position ?? target);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (Drawing || _mesh is null || _failed) return;
        if (e.Button == MouseButtons.Middle)
        {
            _panning = ModifierKeys.HasFlag(Keys.Shift);
            Cursor = Cursors.SizeAll;
            _anchor = e.Location;
        }
        else
        {
            if (e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
            var (normal, point) = UpdateHover(e.Location);
            if (e.Button == MouseButtons.Left && ModifierKeys.HasFlag(Keys.Alt))
            {
                if (_hover is { } sample) Sample?.Invoke(_grid.Get(sample));
                return;
            }
            var target = e.Button == MouseButtons.Left ? _destination : _hover;
            if (target is not { } cell) return;
            _anchor = e.Location;
            _planeNormal = normal;
            _planeStart = point;
            var center = _space.Position(cell) + new Vector3(.5f);
            _planeOffset = normal * Vector3.Dot(center - point, normal);
            _last = cell;
            _stroke.Add(cell);
        }
        _button = e.Button;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_failed) return;
        if (_mesh is null)
        {
            _pendingHover = e.Location;
            return;
        }
        if (_button == MouseButtons.Middle)
        {
            if (_anchor == e.Location) return;
            var delta = new Vector2(e.X - _anchor.X, _anchor.Y - e.Y);
            _anchor = e.Location;
            if (_panning) _pan += delta * ScalePerPixel;
            else
            {
                _yaw -= delta.X * .01f;
                _pitch = Math.Clamp(_pitch - delta.Y * .01f, -1.55f, 1.55f);
                OrientationChanged?.Invoke();
            }
            _hover = _destination = null;
            RequestInteractiveFrame();
        }
        else if (Drawing) ExtendStroke(e.Location);
        else UpdateHover(e.Location);
    }

    private void ExtendStroke(Point point)
    {
        var (origin, direction) = Camera().Ray(point);
        var denominator = Vector3.Dot(_planeNormal, direction);
        if (Math.Abs(denominator) < .001f) return;
        var position = origin + direction * (Vector3.Dot(_planeStart - origin, _planeNormal) / denominator) + _planeOffset;
        if (!_space.Contains(position)) { _last = null; return; }
        var end = _space.At(position);
        if (end == _last) return;
        var start = _space.Position(_last ?? end);
        var delta = _space.Position(end) - start;
        var steps = (int)Math.Max(1, Math.Max(Math.Abs(delta.X), Math.Max(Math.Abs(delta.Y), Math.Abs(delta.Z))));
        for (var i = 1; i <= steps; i++)
        {
            var cell = _space.At(start + delta * (i / (float)steps) + new Vector3(.5f));
            if (!_grid.IsDepthHidden(cell) && (_grid.Get(cell) < 0) == (_button == MouseButtons.Left)) _stroke.Add(cell);
        }
        _last = end;
        RequestInteractiveFrame();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != _button) return;
        if (e.Location != _anchor && e.Button is MouseButtons.Left or MouseButtons.Right) ExtendStroke(e.Location);
        var cells = _stroke.ToArray();
        CancelGesture();
        if (cells.Length > 0) Stroke?.Invoke(cells, e.Button == MouseButtons.Right);
        if (!ClientRectangle.Contains(e.Location)) return;
        if (_mesh is null) _pendingHover = e.Location;
        else UpdateHover(e.Location);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Drawing) return;
        var offset = new Vector2(e.X - Width * .5f, Height * .5f - e.Y);
        var previous = ScalePerPixel;
        _zoom = Math.Clamp(_zoom * MathF.Pow(1.14f, e.Delta / 120f), .25f, 24);
        _pan += offset * (ScalePerPixel - previous);
        UpdateHover(e.Location, redraw: false);
        RequestInteractiveFrame();
    }

    internal void CancelGesture()
    {
        _button = MouseButtons.None;
        _stroke.Clear();
        _pendingHover = null;
        _last = _hover = _destination = null;
        Cursor = Cursors.Cross;
        if (Capture) Capture = false;
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && Drawing) CancelGesture();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!Drawing)
        {
            CancelGesture();
            HoverCell?.Invoke(null, null);
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _gpu?.Dispose();
        _gpu = null;
        _mesh?.Dispose();
        _mesh = null;
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _models?.Dispose();
        base.Dispose(disposing);
    }
}
