using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

// Block "pigment" picker: every imported block texture becomes one tile, so placing blocks reads
// like painting pixels. Search filters the tiles; the selection is shared through the owning panel.
internal sealed class MinecraftBlockPalette : UserControl
{
    private readonly Label _sizeLabel = InspectorModuleStyle.CreateFieldLabel("Block brush size");
    private readonly ModernNumericUpDown _size = new()
    {
        Minimum = 1, Maximum = SceneBlockChunk.CellCount, Value = 1,
        MouseWheelChangesValue = false, AccessibleName = "Block brush size"
    };
    private readonly Button _actions = new() { AutoEllipsis = true, AccessibleName = "Block actions" };
    internal event Action<int>? BrushSizeChanged;
    internal event Action<Button>? ActionsRequested;
    internal void SetBrushOptions(int size, string action)
    {
        if (_size.Value != size) _size.Value = size;
        UiLocalization.SetDataText(_actions, () => UiLocalization.T(action));
    }
    private readonly ModernTextInput _search = new() { AccessibleName = "Search blocks", SearchAppearance = true };
    private readonly ThemedScrollPanel _scroll = new() { UseDocumentScrollBar = true, BackColor = Theme.Field };
    private readonly BlockTileGrid _tiles;
    private readonly Dictionary<(string Asset, int? Tint, bool GrassSide), Bitmap?> _thumbnails = [];
    private int[] _materialOrder = [];
    private int[] _localOrder = [];
    private int[] _priority = [];
    private int _boundCount;
    private Dictionary<string, int> _catalogRanks = [];
    private SceneBlockChunk? _chunk;
    private SceneBlockGrid? _grid;
    private Func<string, BitmapImageRaster?>? _raster;
    private int _selected = -1;

    internal event Action<int>? BlockChosen;

    private readonly bool _materialsOnly;

    internal MinecraftBlockPalette() : this(false) { }

    internal MinecraftBlockPalette(bool materialsOnly)
    {
        _materialsOnly = materialsOnly;
        _tiles = new BlockTileGrid(_scroll) { Dock = DockStyle.Fill, Margin = Padding.Empty };
        _scroll.Content.Controls.Add(_tiles);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = InspectorModuleStyle.SectionSurface;
        AccessibleName = "Block material";
        AccessibleRole = AccessibleRole.List;
        SetStyle(ControlStyles.ResizeRedraw, true);
        _sizeLabel.Dock = DockStyle.None;
        InspectorModuleStyle.StyleField(_size);
        _size.ValueChanged += (_, _) => BrushSizeChanged?.Invoke((int)_size.Value);
        Theme.StyleStandardButton(_actions);
        _actions.Text = "Block actions";
        _actions.Click += (_, _) => ActionsRequested?.Invoke(_actions);
        InspectorModuleStyle.StyleField(_search);
        _search.PlaceholderText = "Search blocks";
        _search.TextChanged += (_, _) => RefreshNames();
        Controls.AddRange([_sizeLabel, _size, _actions, _search, _scroll]);
        if (materialsOnly) _sizeLabel.Visible = _size.Visible = _actions.Visible = false;
        _tiles.CatalogThumbnail = CatalogThumbnail;
        _tiles.Chosen += index =>
        {
            Select(index);
            BlockChosen?.Invoke(index);
        };
        UiLocalization.Watch(this);
    }

    internal int SelectedIndex => _selected;

    private int SearchHeight => Math.Max(ScaleMetric(Theme.ControlHeight), _search.PreferredFieldHeight);
    internal int PreferredHeight => 3 * (SearchHeight + ScaleMetric(8)) + _tiles.TwoRowHeight;

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width, Math.Max(PreferredHeight, proposedSize.Height - _tiles.RowHeight));

    internal void Bind(SceneBlockGrid? grid, Func<string, BitmapImageRaster?>? raster, SceneBlockChunk? chunk = null)
    {
        if (!ReferenceEquals(_grid, grid) || _raster != raster)
        {
            foreach (var thumbnail in _thumbnails.Values) thumbnail?.Dispose();
            _thumbnails.Clear();
            _grid = grid;
            _raster = raster;
            _selected = -1;
        }
        else if (_chunk == chunk && _boundCount == (grid?.Palette.Count ?? 0)) return;
        _boundCount = grid?.Palette.Count ?? 0;
        _chunk = chunk;
        _localOrder = grid is null ? [] : MaterialOrder(grid, chunk);
        if (grid is not null)
        {
            // Older projects may have imported a lit PNG as a non-emitting material.
            var known = grid.Palette.Where(m => m.AssetId is not null)
                .Select(m => (m.Name, m.LightEmission)).ToHashSet();
            _localOrder = _localOrder.Concat(MinecraftCatalogTexture.All.Where(t => !known.Contains((t.Name, t.Emission)))
                .Select(t => t.Index)).ToArray();
        }
        _priority = [];
        _materialOrder = _localOrder;
        RefreshNames();
    }

    internal void Prioritize(SceneBlockGrid grid, int[] priority, Dictionary<string, int> catalogRanks)
    {
        if (_grid != grid) return;
        if (_boundCount != grid.Palette.Count) Bind(grid, _raster, _chunk);
        if (_priority.AsSpan().SequenceEqual(priority) && _catalogRanks.Count == catalogRanks.Count
            && catalogRanks.All(entry => _catalogRanks.GetValueOrDefault(entry.Key) == entry.Value)) return;
        _catalogRanks = catalogRanks;
        _priority = priority;
        // Stable ordering keeps the chunk's preferred biome variants first within each group.
        var order = _localOrder.OrderByDescending(i => MinecraftCatalogTexture.Find(i) is { } texture
            ? catalogRanks.GetValueOrDefault(texture.Name) : priority[i]).ToArray();
        if (_materialOrder.AsSpan().SequenceEqual(order)) return;
        _materialOrder = order;
        if (_search.Text.Trim().Length == 0) RefreshNames();
    }

    private static int[] MaterialOrder(SceneBlockGrid grid, SceneBlockChunk? chunk)
    {
        var order = Enumerable.Range(0, grid.Palette.Count).ToArray();
        if (chunk is not { } area) return order;

        // Prefer local colours within each texture's existing slots. Keep each tile's real brush ID.
        var counts = new int[order.Length];
        const int size = SceneBlockChunk.CellCount;
        for (var y = area.Y * size; y < (area.Y + 1) * size; y++)
        for (var x = area.X * size; x < (area.X + 1) * size; x++)
            foreach (var (_, material) in grid.Column(x, y, visibleOnly: false, chunkDepth: area.Z))
                counts[material]++;

        var variants = order.Where(i => grid.Palette[i].BiomeTintArgb.HasValue)
            .GroupBy(i => (grid.Palette[i].Name, grid.Palette[i].AssetId));
        foreach (var group in variants)
        {
            var sorted = group.OrderByDescending(i => counts[i]).ToArray();
            var index = 0;
            foreach (var slot in group) order[slot] = sorted[index++];
        }
        return order;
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
            var translated = new HashSet<string>(StringComparer.Ordinal);
            foreach (var index in filter.Length == 0 ? _materialOrder : _localOrder)
            {
                var catalog = MinecraftCatalogTexture.Find(index);
                var id = catalog?.Name ?? grid.Palette[index].Name;
                var name = MinecraftBlockNames.DisplayName(id);
                if (name.StartsWith("minecraft:", StringComparison.Ordinal)) name = name["minecraft:".Length..];
                var displayName = catalog is null && grid.Palette[index].BlockProperties is { } properties
                    ? $"{name} ({properties})" : name;
                if (filter.Length != 0 && !displayName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && !id.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                // Some packs ship a second PNG named after the translated block.
                if (catalog is not null && translated.Contains(id) && index != _selected) continue;
                if (name != MinecraftLightMaterials.VanillaBlockName(id)) translated.Add("minecraft:" + name);
                if (catalog is not null)
                {
                    tiles.Add(new BlockTileGrid.Tile(index, name, null, BlockGridMaterial.IsFlatGroundCover(id),
                        catalog.Emission > 0));
                    continue;
                }
                var material = grid.Palette[index];
                if (material.AssetId is not null && Thumbnail(material.AssetId, material.BiomeTintArgb, material.BiomeTintGrassSide) is { } thumbnail)
                    tiles.Add(new BlockTileGrid.Tile(index, displayName, thumbnail, BlockGridMaterial.IsFlatGroundCover(id),
                        material.LightEmission > 0));
            }
        }
        // Start on the first block so a fresh palette is immediately usable as a brush colour.
        if (_selected < 0 && tiles.Count != 0) _selected = tiles[0].Index;
        _tiles.SetTiles(tiles, _selected);
    }

    private Bitmap? CatalogThumbnail(int index)
    {
        if (MinecraftCatalogTexture.Find(index) is not { } texture) return null;
        var key = (texture.FilePath, (int?)null, false);
        if (_thumbnails.TryGetValue(key, out var cached)) return cached;
        Bitmap? thumbnail = null;
        try
        {
            MinecraftSectionImport.ReadBlockTexture(texture.FilePath, image =>
            {
                var size = ScaleMetric(28);
                thumbnail = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
                using var graphics = Graphics.FromImage(thumbnail);
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.DrawImage(image, new Rectangle(0, 0, size, size), MinecraftCatalogTexture.FirstFrame(image), GraphicsUnit.Pixel);
            });
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException)
        {
            thumbnail?.Dispose();
            thumbnail = null;
        }
        return _thumbnails[key] = thumbnail;
    }

    private Bitmap? Thumbnail(string assetId, int? tint, bool grassSide)
    {
        var key = (assetId, tint, grassSide);
        if (_thumbnails.TryGetValue(key, out var cached)) return cached;
        var raster = _raster?.Invoke(assetId);
        if (raster is not null && tint.HasValue)
            raster = BitmapImageRasterizer.ApplyObjectAppearance(raster,
                raster.Key with { BiomeTintArgb = tint, BiomeTintGrassSide = grassSide });
        var thumbnail = CreateThumbnail(raster);
        _thumbnails[key] = thumbnail;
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
        if (IsDisposed || _sizeLabel is null) return;
        var split = Math.Max((int)(ClientSize.Width * .48), Math.Min(ScaleMetric(115), ClientSize.Width - ScaleMetric(68)));
        var gap = ScaleMetric(8);
        _sizeLabel.SetBounds(0, 0, Math.Max(1, split - gap), SearchHeight);
        _size.SetBounds(split, 0, ClientSize.Width - split, SearchHeight);
        _actions.SetBounds(0, _size.Bottom + gap, ClientSize.Width, SearchHeight);
        _search.SetBounds(0, _materialsOnly ? 0 : _actions.Bottom + gap, ClientSize.Width, SearchHeight);
        var gridTop = _search.Bottom + ScaleMetric(8);
        _scroll.SetBounds(0, gridTop, ClientSize.Width, Math.Max(1, ClientSize.Height - gridTop));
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
    private sealed class BlockTileGrid : Control
    {
        private readonly ThemedScrollPanel _scroll;
        private readonly List<Tile> _tiles = [];
        private readonly ToolTip _nameToolTip = new();
        private int _selected = -1;
        private int _hovered = -1;
        private Font? _captionFont;

        internal readonly record struct Tile(int Index, string Name, Bitmap? Thumbnail, bool Flat, bool EmitsLight);

        internal Func<int, Bitmap?>? CatalogThumbnail { get; set; }
        internal event Action<int>? Chosen;

        internal BlockTileGrid(ThemedScrollPanel scroll)
        {
            _scroll = scroll;
            _scroll.VirtualScrollChanged += OnScrolled;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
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
            _scroll.RestoreScrollPosition(0);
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
        internal int RowHeight => TileSize + TileGap + CaptionHeight;
        internal int TwoRowHeight => 2 * RowHeight + TileGap;

        private Font CaptionFont => _captionFont ??= new Font(Font.FontFamily, Math.Max(6f, Font.Size - 1f));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _scroll.VirtualScrollChanged -= OnScrolled;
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
            return new Rectangle(TileGap + column * (TileSize + TileGap), TileGap + row * RowHeight,
                TileSize, TileSize + CaptionHeight);
        }

        private void UpdateScrollExtent()
        {
            var rows = (_tiles.Count + Columns - 1) / Columns;
            _scroll.SetVirtualHeight(rows * RowHeight + TileGap);
        }

        private void OnScrolled()
        {
            _hovered = -1;
            _nameToolTip.SetToolTip(this, null);
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollExtent();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var background = new SolidBrush(Theme.Field)) e.Graphics.FillRectangle(background, ClientRectangle);
            var offset = new Point(0, -_scroll.ScrollPosition);
            var first = Math.Max(0, -offset.Y / RowHeight) * Columns;
            var end = Math.Min(_tiles.Count, ((ClientSize.Height - offset.Y) / RowHeight + 1) * Columns);
            for (var slot = first; slot < end; slot++)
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
                if ((tile.Thumbnail ?? CatalogThumbnail?.Invoke(tile.Index)) is { } thumbnail)
                {
                    var size = Math.Min(iconBounds.Width, iconBounds.Height) - TileGap * 2;
                    var target = new Rectangle(iconBounds.X + (iconBounds.Width - size) / 2,
                        iconBounds.Y + (iconBounds.Height - size) / 2, size, size);
                    e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                    e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    e.Graphics.DrawImage(thumbnail, target);
                }
                if (tile.Flat) DrawMaterialMark(e.Graphics, iconBounds, sun: false);
                if (tile.EmitsLight) DrawMaterialMark(e.Graphics, iconBounds, sun: true, left: tile.Flat);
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

        private void DrawMaterialMark(Graphics graphics, Rectangle bounds, bool sun, bool left = false)
        {
            var state = graphics.Save();
            var x = left ? bounds.Left + LogicalToDeviceUnits(2) : bounds.Right - LogicalToDeviceUnits(18);
            graphics.TranslateTransform(x, bounds.Y + LogicalToDeviceUnits(2));
            graphics.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.Default;
            using var background = new SolidBrush(Theme.Field);
            using var face = new SolidBrush(Theme.Accent);
            using var edge = new Pen(Theme.Text, 1.2f) { LineJoin = LineJoin.Round };
            graphics.FillEllipse(background, 0, 0, 16, 16);
            if (sun)
            {
                graphics.TranslateTransform(8, 8);
                graphics.FillEllipse(face, -3, -3, 6, 6);
                for (var ray = 0; ray < 8; ray++)
                {
                    graphics.DrawLine(edge, 0, 4.5f, 0, 6.5f);
                    graphics.RotateTransform(45);
                }
            }
            else
            {
                graphics.FillPolygon(face, new Point[] { new(2, 8), new(8, 5), new(14, 8), new(8, 11) });
                graphics.DrawLines(edge, new Point[] { new(3, 10), new(8, 12), new(13, 10) });
            }
            graphics.Restore(state);
        }

        private int SlotAt(Point location)
        {
            var point = new Point(location.X, location.Y + _scroll.ScrollPosition);
            var row = (point.Y - TileGap) / RowHeight;
            var column = (point.X - TileGap) / (TileSize + TileGap);
            var slot = row * Columns + column;
            return (uint)slot < _tiles.Count && TileBounds(slot).Contains(point) ? slot : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var slot = SlotAt(e.Location);
            var hovered = slot < 0 ? -1 : _tiles[slot].Index;
            if (hovered == _hovered) return;
            _hovered = hovered;
            var tooltip = slot < 0 ? null : _tiles[slot].Name;
            if (slot >= 0 && _tiles[slot].Flat) tooltip += " · " + UiLocalization.T("Flat ground cover");
            if (slot >= 0 && _tiles[slot].EmitsLight) tooltip += " · " + UiLocalization.T("Light source");
            _nameToolTip.SetToolTip(this, tooltip);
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
