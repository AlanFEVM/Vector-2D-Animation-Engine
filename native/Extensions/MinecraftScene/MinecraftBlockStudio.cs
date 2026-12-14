using System.Drawing.Drawing2D;
using System.Numerics;
using Cell = VectorAnimationEngine.SceneBlockGrid.Cell;

namespace VectorAnimationEngine;

internal sealed class MinecraftBlockStudio : Form
{
    private readonly MinecraftBlockViewport _view;
    private readonly MinecraftBlockPalette _palette = new(materialsOnly: true);
    private readonly Button _undo = Command("Undo");
    private readonly Button _redo = Command("Redo");
    private readonly Button _archive = Command("Model resources…");
    private readonly Label _position = Caption();
    private readonly Label _resources = Caption();
    private readonly Label _material = Caption();
    private readonly SceneBlockChunk _chunk;
    private readonly Func<string, BitmapImageRaster?> _raster;
    private SceneBlockGrid _grid;
    private string? _archiveName;

    internal event Action<IReadOnlyList<Cell>, bool>? Stroke;
    internal event Action<bool>? History;
    internal event Action<string?>? ArchiveChanged;
    internal int Material => _palette.SelectedIndex;

    internal MinecraftBlockStudio(SceneBlockGrid grid, SceneBlockChunk chunk,
        Func<string, BitmapImageRaster?> raster, int material)
    {
        _chunk = chunk;
        _grid = grid;
        _raster = raster;
        Text = $"{UiLocalization.T("3D block building")}   ·   {chunk.X}, {chunk.Y}, {chunk.Z}";
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MinimumSize = new(800, 520);
        ClientSize = new(1090, 690);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 4, Padding = new Padding(10), BackColor = Theme.Panel
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 254));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        var reset = Command("Fit chunk");
        var done = Command("Back to 2D");
        Theme.StylePrimaryButton(done);
        toolbar.Controls.AddRange([_undo, _redo, reset, _archive, done]);
        layout.Controls.Add(toolbar, 0, 0);
        layout.SetColumnSpan(toolbar, 3);
        layout.Controls.Add(_material, 3, 0);
        _view = new(grid, chunk, raster) { Dock = DockStyle.Fill, Margin = new Padding(2, 3, 9, 3) };
        layout.Controls.Add(_view, 0, 1);
        layout.SetColumnSpan(_view, 3);
        _palette.Dock = DockStyle.Fill;
        layout.Controls.Add(_palette, 3, 1);
        var front = Caption();
        front.ForeColor = Theme.AccentLabel;
        var orientation = new FrontIndicator(_view, front);
        layout.Controls.Add(orientation, 0, 2);
        layout.SetRowSpan(orientation, 2);
        layout.Controls.Add(front, 1, 2);
        layout.Controls.Add(_position, 2, 2);
        layout.Controls.Add(_resources, 3, 2);
        var hint = Caption();
        hint.Text = UiLocalization.T("Left drag: place    Right drag: erase    Alt+click: sample    Middle drag: orbit    Shift+middle: pan    Wheel: zoom");
        hint.ForeColor = Theme.Muted;
        layout.Controls.Add(hint, 1, 3);
        layout.SetColumnSpan(hint, 3);
        Controls.Add(layout);
        _undo.Click += (_, _) => History?.Invoke(false);
        _redo.Click += (_, _) => History?.Invoke(true);
        reset.Click += (_, _) => _view.ResetView();
        done.Click += (_, _) => Close();
        _archive.Click += (_, _) =>
        {
            if (_archiveName is null)
            {
                ChooseArchive();
                return;
            }
            var menu = new AnimatedContextMenuStrip();
            menu.Items.Add(UiLocalization.T("Model resources…"), null, (_, _) => ChooseArchive());
            menu.Items.Add(UiLocalization.T("Project textures"), null, (_, _) => UseProjectTextures());
            menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(_archive, new Point(0, _archive.Height));
        };
        _view.Stroke += (cells, erase) => Stroke?.Invoke(cells, erase);
        _view.Sample += SelectMaterial;
        _palette.BlockChosen += SelectMaterial;
        _view.HoverCell += (hit, destination) =>
        {
            var name = hit is { } occupied ? NameOf(_grid.Get(occupied)) : "";
            var source = hit is { } cell ? $"X {cell.X}   Y {cell.Y}   Z {cell.Depth}" : "";
            var next = destination is { } target ? $"   →   X {target.X}   Y {target.Y}   Z {target.Depth}" : "";
            _position.Text = $"{source}{next}     {name}";
        };
        _view.PreviewReady += fallback =>
        {
            _resources.Text = _archiveName is null ? UiLocalization.T("Project textures")
                : $"{string.Format(UiLocalization.T("{0} simplified"), fallback)}   ·   {_archiveName}";
        };
        _view.PreviewFailed += () =>
        {
            ArchiveChanged?.Invoke(null);
            ModernMessageDialog.Show(this, UiLocalization.T("3D preview unavailable. Check the GPU and model resources."),
                UiLocalization.T("3D block building"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        };
        Deactivate += (_, _) => _view.CancelGesture();
        Shown += (_, _) => _view.Focus();
        Bind(grid, material, false, false);
    }

    private sealed class FrontIndicator : Control
    {
        private readonly MinecraftBlockViewport _view;
        private readonly Label _caption;
        private MinecraftBlockCamera _camera;
        private bool _visibleFront;

        internal FrontIndicator(MinecraftBlockViewport view, Label caption)
        {
            _view = view;
            _caption = caption;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            _view.OrientationChanged += UpdateOrientation;
            UpdateOrientation();
        }

        private void UpdateOrientation()
        {
            _camera = _view.OrientationCamera;
            // Import maps the face nearest the 2D viewer to local +Z for every section orientation.
            var distance = _camera.Eye.Z - _view.ChunkSize.Z;
            _visibleFront = distance > 0;
            var text = Math.Abs(distance) < .04f * _view.ChunkSize.Length() ? UiLocalization.T("2D front · edge-on")
                : _visibleFront ? UiLocalization.T("2D front · visible") : UiLocalization.T("2D front · hidden");
            if (_caption.Text != text) _caption.Text = AccessibleName = text;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var size = _view.ChunkSize;
            var eye = _camera.Eye;
            var scale = Math.Min(Width, Height) * .48f;
            var points = new PointF[8];
            for (var i = 0; i < points.Length; i++)
            {
                var corner = new Vector3(i & 1, (i >> 1) & 1, i >> 2) * size;
                var clip = Vector4.Transform(new Vector4(corner, 1), _camera.ViewProjection);
                points[i] = new(Width * .5f + scale * clip.X / clip.W, Height * .5f - scale * clip.Y / clip.W);
            }

            var graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = new Pen(Theme.Mix(Theme.Panel, Theme.Muted, .65f), DeviceDpi / 96f);
            using var surface = new SolidBrush(Theme.Mix(Theme.Panel, Theme.Muted, .22f));
            void Face(int a, int b, int c, int d)
            {
                PointF[] polygon = [points[a], points[b], points[c], points[d]];
                graphics.FillPolygon(surface, polygon);
                graphics.DrawPolygon(outline, polygon);
            }

            if (eye.X < 0) Face(0, 2, 6, 4);
            if (eye.X > size.X) Face(1, 3, 7, 5);
            if (eye.Y < 0) Face(0, 1, 5, 4);
            if (eye.Y > size.Y) Face(2, 3, 7, 6);
            if (eye.Z < 0) Face(0, 1, 3, 2);

            PointF[] front = [points[4], points[5], points[7], points[6]];
            var edgeColor = Theme.IsLight ? Theme.AccentLabel : Theme.Mix(Theme.Accent, Theme.Text, .25f);
            using var edge = new Pen(edgeColor, 1.8f * DeviceDpi / 96f) { LineJoin = LineJoin.Round };
            if (_visibleFront)
            {
                surface.Color = Theme.Accent;
                graphics.FillPolygon(surface, front);
            }
            else edge.DashStyle = DashStyle.Dash;
            graphics.DrawPolygon(edge, front);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _view.OrientationChanged -= UpdateOrientation;
            base.Dispose(disposing);
        }
    }

    private static Button Command(string caption)
    {
        var button = new Button { Text = UiLocalization.T(caption), AutoSize = true, MinimumSize = new(66, Theme.ControlHeight) };
        Theme.StyleStandardButton(button);
        return button;
    }

    private static Label Caption() => new()
    {
        Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Theme.Text, UseMnemonic = false
    };

    internal void Report(string message) => _position.Text = UiLocalization.T(message);

    private string NameOf(int index)
    {
        if (MinecraftCatalogTexture.Find(index) is { } texture) return MinecraftBlockNames.DisplayName(texture.Name);
        if ((uint)index >= _grid.Palette.Count) return "";
        var material = _grid.Palette[index];
        var name = MinecraftBlockNames.DisplayName(material.Name);
        return material.BlockProperties is { } props ? $"{name} ({props})" : name;
    }

    internal void Bind(SceneBlockGrid grid, int material, bool canUndo, bool canRedo)
    {
        _grid = grid;
        _view.RefreshGrid(grid);
        _palette.Bind(grid, _raster, _chunk);
        SelectMaterial(material >= 0 ? material : _palette.SelectedIndex);
        _undo.Enabled = canUndo;
        _redo.Enabled = canRedo;
        _position.Text = "";
    }

    private void SelectMaterial(int index)
    {
        _palette.Select(index);
        _material.Text = NameOf(index);
        if (Visible) _view.Focus();
    }

    private void ChooseArchive()
    {
        using var dialog = new OpenFileDialog
        {
            Title = UiLocalization.T("Model resources…"), Filter = "JAR / ZIP|*.jar;*.zip", CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) LoadArchive(dialog.FileName);
    }

    private void UseProjectTextures()
    {
        _archiveName = null;
        _view.SetModels(null);
        ArchiveChanged?.Invoke(null);
    }

    internal void LoadArchive(string path)
    {
        try
        {
            var models = new MinecraftBlockModels(path);
            _archiveName = Path.GetFileName(path);
            _view.SetModels(models);
            ArchiveChanged?.Invoke(path);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            if (_archiveName is null) ArchiveChanged?.Invoke(null);
            ModernMessageDialog.Show(this, UiLocalization.T("Choose a JAR or ZIP containing blockstates and block models."),
                UiLocalization.T("3D block building"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (_view.Drawing) _view.CancelGesture();
            else Close();
            return true;
        }
        if (!_palette.ContainsFocus && !_view.Drawing && keyData is (Keys.Control | Keys.Z) or (Keys.Control | Keys.Y))
        {
            var redo = keyData == (Keys.Control | Keys.Y);
            if ((redo ? _redo : _undo).Enabled) History?.Invoke(redo);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
