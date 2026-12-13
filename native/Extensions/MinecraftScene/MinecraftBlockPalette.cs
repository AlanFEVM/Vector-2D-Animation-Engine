using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

// Block "pigment" picker: every imported block texture becomes one tile, so placing blocks reads
// like painting pixels. Search filters the tiles; the selection is shared through the owning panel.
internal sealed class MinecraftBlockPalette : UserControl
{
    private readonly ModernTextInput _search = new() { AccessibleName = "Search blocks", SearchAppearance = true };
    private readonly BlockTileGrid _tiles = new();
    private readonly Dictionary<string, Bitmap?> _thumbnails = new(StringComparer.Ordinal);
    private SceneBlockGrid? _grid;
    private Func<string, BitmapImageRaster?>? _raster;
    private int _selected = -1;

    internal event Action<int>? BlockChosen;

    internal MinecraftBlockPalette()
    {
        AutoScaleMode = AutoScaleMode.None;
        BackColor = InspectorModuleStyle.SectionSurface;
        AccessibleName = "Block material";
        AccessibleRole = AccessibleRole.List;
        SetStyle(ControlStyles.ResizeRedraw, true);
        InspectorModuleStyle.StyleField(_search);
        _search.PlaceholderText = "Search blocks";
        _search.TextChanged += (_, _) => RefreshNames();
        Controls.AddRange([_search, _tiles]);
        _tiles.Chosen += index =>
        {
            if (_selected == index) return;
            Select(index);
            BlockChosen?.Invoke(index);
        };
        UiLocalization.Watch(this);
    }

    internal int SelectedIndex => _selected;

    private int SearchHeight => Math.Max(ScaleMetric(Theme.ControlHeight), _search.PreferredFieldHeight);
    internal int PreferredHeight => SearchHeight + ScaleMetric(8) + _tiles.TwoRowHeight;

    public override Size GetPreferredSize(Size proposedSize) => new(proposedSize.Width, PreferredHeight);

    internal void Bind(SceneBlockGrid? grid, Func<string, BitmapImageRaster?>? raster)
    {
        if (ReferenceEquals(_grid, grid) && _raster == raster) return;
        foreach (var thumbnail in _thumbnails.Values) thumbnail?.Dispose();
        _thumbnails.Clear();
        _grid = grid;
        _raster = raster;
        _selected = -1;
        RefreshNames();
    }

    internal void Select(int material)
    {
        _selected = material;
        _tiles.Select(material);
    }

    internal void RefreshNames()
    {
        var tiles = new List<BlockTileGrid.Tile>();
        if (_grid is { } grid)
        {
            var filter = _search.Text.Trim();
            for (var index = 0; index < grid.Palette.Count; index++)
            {
                var material = grid.Palette[index];
                if (material.AssetId is null) continue;
                var name = MinecraftBlockNames.DisplayName(material.Name);
                if (name.StartsWith("minecraft:", StringComparison.Ordinal)) name = name["minecraft:".Length..];
                if (filter.Length != 0 && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && !material.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                if (Thumbnail(material.AssetId) is { } thumbnail)
                    tiles.Add(new BlockTileGrid.Tile(index, name, thumbnail));
            }
        }
        // Start on the first block so a fresh palette is immediately usable as a brush colour.
        if (_selected < 0 && tiles.Count != 0) _selected = tiles[0].Index;
        _tiles.SetTiles(tiles, _selected);
    }

    private Bitmap? Thumbnail(string assetId)
    {
        if (_thumbnails.TryGetValue(assetId, out var cached)) return cached;
        var thumbnail = CreateThumbnail(_raster?.Invoke(assetId));
        _thumbnails[assetId] = thumbnail;
        return thumbnail;
    }

    private Bitmap? CreateThumbnail(BitmapImageRaster? raster)
    {
        if (raster is null) return null;
        var size = ScaleMetric(28);
        try
        {
            using var lease = raster.AcquireBitmap();
            var thumbnail = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(thumbnail);
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.DrawImage(lease.Bitmap, new Rectangle(0, 0, size, size));
            return thumbnail;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (IsDisposed) return;
        _search.SetBounds(0, 0, ClientSize.Width, SearchHeight);
        var gridTop = _search.Bottom + ScaleMetric(8);
        _tiles.SetBounds(0, gridTop, ClientSize.Width, Math.Max(1, ClientSize.Height - gridTop));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var thumbnail in _thumbnails.Values) thumbnail?.Dispose();
            _thumbnails.Clear();
        }
        base.Dispose(disposing);
    }

    private int ScaleMetric(int logical) => (int)Math.Round(logical * DeviceDpi / 96d);

    // Owner-drawn tile grid: no child control per block, so a palette with hundreds of textures
    // stays cheap and keeps one hit-test/selection path.
    private sealed class BlockTileGrid : ScrollableControl
    {
        private readonly List<Tile> _tiles = [];
        private readonly ToolTip _nameToolTip = new();
        private int _selected = -1;
        private int _hovered = -1;
        private Font? _captionFont;

        internal readonly record struct Tile(int Index, string Name, Bitmap? Thumbnail);

        internal event Action<int>? Chosen;

        internal BlockTileGrid()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoScroll = true;
            BackColor = Theme.Field;
            ForeColor = Theme.Text;
            Font = Theme.UiFont();
            AccessibleName = "Block palette";
            AccessibleRole = AccessibleRole.List;
            Cursor = Cursors.Hand;
            Theme.StyleToolTip(_nameToolTip);
        }

        internal void SetTiles(List<Tile> tiles, int selected)
        {
            _tiles.Clear();
            _tiles.AddRange(tiles);
            _selected = selected;
            _hovered = -1;
            _nameToolTip.SetToolTip(this, null);
            UpdateScrollExtent();
            Invalidate();
        }

        internal void Select(int material)
        {
            _selected = material;
            Invalidate();
        }

        private int TileSize => LogicalToDeviceUnits(52);
        private int TileGap => LogicalToDeviceUnits(6);
        private int CaptionHeight => Math.Max(CaptionFont.Height, LogicalToDeviceUnits(14)) + LogicalToDeviceUnits(6);
        internal int TwoRowHeight => 2 * (TileSize + CaptionHeight) + 3 * TileGap;

        private Font CaptionFont => _captionFont ??= new Font(Font.FontFamily, Math.Max(6f, Font.Size - 1f));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _captionFont?.Dispose();
                _nameToolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private int Columns => Math.Max(1, (ClientSize.Width - TileGap) / (TileSize + TileGap));

        private Rectangle TileBounds(int slot)
        {
            var column = slot % Columns;
            var row = slot / Columns;
            return new Rectangle(TileGap + column * (TileSize + TileGap), TileGap + row * (TileSize + TileGap + CaptionHeight),
                TileSize, TileSize + CaptionHeight);
        }

        private void UpdateScrollExtent()
        {
            var rows = (_tiles.Count + Columns - 1) / Columns;
            AutoScrollMinSize = new Size(0, rows * (TileSize + TileGap + CaptionHeight) + TileGap);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollExtent();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var background = new SolidBrush(Theme.Field)) e.Graphics.FillRectangle(background, ClientRectangle);
            var offset = AutoScrollPosition;
            for (var slot = 0; slot < _tiles.Count; slot++)
            {
                var bounds = TileBounds(slot);
                bounds.Offset(offset.X, offset.Y);
                if (!bounds.IntersectsWith(ClientRectangle)) continue;
                var tile = _tiles[slot];
                var selected = tile.Index == _selected;
                var hovered = tile.Index == _hovered;
                var iconBounds = new Rectangle(bounds.X, bounds.Y, bounds.Width, TileSize);
                if (selected || hovered)
                {
                    using var highlight = new SolidBrush(selected ? Theme.AccentSurface : Theme.PanelHover);
                    e.Graphics.FillRectangle(highlight, iconBounds);
                }
                if (tile.Thumbnail is { } thumbnail)
                {
                    var size = Math.Min(iconBounds.Width, iconBounds.Height) - TileGap * 2;
                    var target = new Rectangle(iconBounds.X + (iconBounds.Width - size) / 2,
                        iconBounds.Y + (iconBounds.Height - size) / 2, size, size);
                    e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                    e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    e.Graphics.DrawImage(thumbnail, target);
                }
                using var border = new Pen(selected ? Theme.Accent : Theme.Border);
                e.Graphics.DrawRectangle(border, iconBounds.X, iconBounds.Y, iconBounds.Width - 1, iconBounds.Height - 1);
                var captionBounds = new Rectangle(bounds.X, iconBounds.Bottom + LogicalToDeviceUnits(2),
                    bounds.Width, CaptionHeight - LogicalToDeviceUnits(2));
                TextRenderer.DrawText(e.Graphics, tile.Name, CaptionFont, captionBounds,
                    selected ? Theme.Text : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                        | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }

        private int SlotAt(Point location)
        {
            var point = new Point(location.X - AutoScrollPosition.X, location.Y - AutoScrollPosition.Y);
            for (var slot = 0; slot < _tiles.Count; slot++)
                if (TileBounds(slot).Contains(point)) return slot;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var slot = SlotAt(e.Location);
            var hovered = slot < 0 ? -1 : _tiles[slot].Index;
            if (hovered == _hovered) return;
            _hovered = hovered;
            _nameToolTip.SetToolTip(this, slot < 0 ? null : _tiles[slot].Name);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hovered < 0) return;
            _hovered = -1;
            _nameToolTip.SetToolTip(this, null);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var slot = SlotAt(e.Location);
            if (slot < 0) return;
            Chosen?.Invoke(_tiles[slot].Index);
        }
    }
}
