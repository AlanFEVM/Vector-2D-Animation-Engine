using System.Drawing.Drawing2D;
using static VectorAnimationEngine.McParticleControls;

namespace VectorAnimationEngine;

internal sealed class McParticleGallery : Control
{
    private readonly ThemedScrollPanel _scroll;
    private readonly ToolTip _tip = new();
    private readonly Dictionary<string, Bitmap> _thumbnails = [];
    private readonly System.Windows.Forms.Timer _hoverTimer = new() { Interval = 50 };
    private (string Id, string Label, string Mode, int Frames)[] _items = [];
    private McParticleSimulation? _hoverSimulation;
    private int _hover = -1;
    private int _cursor;
    private int _age;
    private string? _selected;

    internal event Action<string>? Chosen;

    internal McParticleGallery(ThemedScrollPanel scroll)
    {
        _scroll = scroll;
        _scroll.VirtualScrollChanged += ClearHover;
        DoubleBuffered = ResizeRedraw = true;
        BackColor = Theme.Field;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.List;
        Font = Theme.UiFont(8.5f);
        Theme.StyleToolTip(_tip);
        _hoverTimer.Tick += (_, _) =>
        {
            _age = (_age + 1) % 40;
            if (_hover >= 0) Invalidate(Cell(_hover));
        };
        VisibleChanged += (_, _) => { if (!Visible) ClearHover(); };
        GotFocus += (_, _) => Invalidate();
        LostFocus += (_, _) => Invalidate();
    }

    private int Gap => LogicalToDeviceUnits(4);
    private int Columns => Math.Max(1, (Width - Gap) / LogicalToDeviceUnits(Chinese ? 60 : 68));
    private int RowHeight => LogicalToDeviceUnits(52) + Math.Max(Font.Height, LogicalToDeviceUnits(18));

    internal void Filter(string query, int filter)
    {
        query = query.Trim();
        _items = McParticleCatalog.Items.Where(item =>
            (item.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                || DisplayLabel(item.Id, item.Label).Contains(query, StringComparison.OrdinalIgnoreCase))
            && (filter switch
            {
                1 => item.Frames > 1 && item.Mode != "preset",
                2 => item.Frames <= 1 && item.Mode != "preset",
                3 => item.Mode == "preset",
                _ => true
            })).ToArray();
        _scroll.RestoreScrollPosition(0);
        ClearHover();
        AdjustExtent();
        Highlight(_selected, reveal: false);
    }

    internal void Highlight(string? id, bool reveal = true)
    {
        _selected = id;
        var index = Array.FindIndex(_items, item => item.Id == id);
        _cursor = Math.Max(0, index);
        if (reveal && index >= 0) RevealCursor();
        Invalidate();
    }

    internal static string DisplayLabel(string id, string label) =>
        Chinese ? label : System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
            id.Replace("preset_", "").Replace('_', ' '));

    private void AdjustExtent() => _scroll.SetVirtualHeight(((_items.Length + Columns - 1) / Columns) * RowHeight + Gap);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_scroll is null) return;
        ClearHover();
        AdjustExtent();
    }

    private Rectangle Cell(int index)
    {
        var col = index % Columns;
        var x = (Width - Gap) * col / Columns;
        return new Rectangle(Gap + x, Gap + index / Columns * RowHeight - _scroll.ScrollPosition,
            Math.Max(1, (Width - Gap) * (col + 1) / Columns - x - Gap), RowHeight - Gap);
    }

    private int Hit(Point pt)
    {
        if (Width <= Gap || pt.X < Gap) return -1;
        var column = (pt.X - Gap) * Columns / (Width - Gap);
        var index = (_scroll.ScrollPosition + pt.Y - Gap) / RowHeight * Columns + column;
        return index >= 0 && index < _items.Length && Cell(index).Contains(pt) ? index : -1;
    }

    private void ClearHover()
    {
        _hover = -1;
        _hoverTimer.Stop();
        _hoverSimulation?.Dispose();
        _hoverSimulation = null;
        _tip.SetToolTip(this, null);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ClearHover();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var index = Hit(e.Location);
        if (index == _hover) return;
        ClearHover();
        if (index < 0) return;
        _hover = index;
        var item = _items[index];
        _tip.SetToolTip(this, $"{DisplayLabel(item.Id, item.Label)} · {item.Id}");
        if (!UiMotion.AnimationsEnabled) return;
        _hoverSimulation = new(new McParticleSettings { Id = item.Id, Duration = 40 }, null, 20);
        _age = 0;
        _hoverTimer.Start();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        var index = Hit(e.Location);
        if (e.Button == MouseButtons.Left && index >= 0) Chosen?.Invoke(_items[index].Id);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_items.Length == 0) return;
        switch (e.KeyCode)
        {
            case Keys.Enter:
            case Keys.Space:
                Chosen?.Invoke(_items[_cursor].Id);
                break;
            case Keys.Left: _cursor--; break;
            case Keys.Right: _cursor++; break;
            case Keys.Up: _cursor -= Columns; break;
            case Keys.Down: _cursor += Columns; break;
            case Keys.Home: _cursor = 0; break;
            case Keys.End: _cursor = _items.Length - 1; break;
            default: return;
        }
        e.SuppressKeyPress = true;
        _cursor = Math.Clamp(_cursor, 0, _items.Length - 1);
        RevealCursor();
    }

    private void RevealCursor()
    {
        var bounds = Cell(_cursor);
        if (bounds.Top < 0) _scroll.RestoreScrollPosition(_scroll.ScrollPosition + bounds.Top - Gap);
        if (bounds.Bottom > Height) _scroll.RestoreScrollPosition(_scroll.ScrollPosition + bounds.Bottom - Height + Gap);
        AccessibleDescription = DisplayLabel(_items[_cursor].Id, _items[_cursor].Label);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Field);
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        if (_items.Length == 0)
            TextRenderer.DrawText(g, L("No matches", "没有匹配项"), Font, ClientRectangle, Theme.Muted, flags);
        var first = _scroll.ScrollPosition / RowHeight * Columns;
        for (var index = first; index < _items.Length; index++)
        {
            var bounds = Cell(index);
            if (bounds.Y >= Height) break;
            if (!bounds.IntersectsWith(e.ClipRectangle)) continue;
            var (id, label, _, frames) = _items[index];
            var selected = id == _selected;
            var tile = new Rectangle(bounds.X, bounds.Y, bounds.Width, LogicalToDeviceUnits(44));
            using var brush = new SolidBrush(selected ? Theme.AccentSurface : _hover == index ? Theme.PanelHover : Theme.Panel);
            g.FillRectangle(brush, tile);
            var saved = g.Save();
            g.SetClip(tile, CombineMode.Intersect);
            if (index == _hover && _hoverSimulation is not null)
                McParticlePreview.DrawSprites(g, _hoverSimulation.Frame(_age),
                    new PointF(tile.X + tile.Width / 2f, tile.Y + tile.Height / 2f), tile.Height / 3.5f);
            else
            {
                if (!_thumbnails.TryGetValue(id, out var bitmap))
                    _thumbnails[id] = bitmap = McParticleCatalog.Thumbnail(id, 48);
                var edge = Math.Min(tile.Width, tile.Height) - Gap;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                if (edge > 0) g.DrawImage(bitmap, tile.X + (tile.Width - edge) / 2, tile.Y + (tile.Height - edge) / 2, edge, edge);
            }
            g.Restore(saved);
            if (frames > 1)
                TextRenderer.DrawText(g, frames.ToString(), Font, tile, Theme.PanelSecondaryText,
                    TextFormatFlags.Top | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            if (selected)
            {
                using var pen = new Pen(Theme.Accent, LogicalToDeviceUnits(2));
                g.DrawRectangle(pen, tile.X, tile.Y, tile.Width - 1, tile.Height - 1);
            }
            if (Focused && index == _cursor) ControlPaint.DrawFocusRectangle(g, bounds, Theme.Text, Theme.Field);
            TextRenderer.DrawText(g, DisplayLabel(id, label), Font,
                new Rectangle(bounds.X, tile.Bottom, bounds.Width, bounds.Bottom - tile.Bottom),
                selected || _hover == index ? Theme.Text : Theme.PanelSecondaryText, flags);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _scroll.VirtualScrollChanged -= ClearHover;
            _hoverTimer.Dispose();
            _hoverSimulation?.Dispose();
            _tip.Dispose();
            foreach (var image in _thumbnails.Values) image.Dispose();
            _thumbnails.Clear();
        }
        base.Dispose(disposing);
    }
}
