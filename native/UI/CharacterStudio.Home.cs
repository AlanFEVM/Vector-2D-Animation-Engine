using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed partial class CharacterStudio
{
    private static string CategoryName(CharacterAssetKind kind) => kind switch
    {
        CharacterAssetKind.Weapon => T("Weapons", "武器"),
        CharacterAssetKind.Misc => T("Misc", "杂物"),
        _ => T("Characters", "角色")
    };

    private readonly CategoryCard[] _categories = Enum.GetValues<CharacterAssetKind>()
        .Select(kind => new CategoryCard(kind)).ToArray();
    private readonly List<(int Index, Rectangle Bounds)> _cards = [];
    private CharacterAssetKind? _category;
    private bool AtHome => _expanded && !Adding && _category == null && string.IsNullOrWhiteSpace(_name.Text);
    private int[] _allIndices = [];
    private int[] GalleryIndices => AtHome ? [] : _expanded ? _allIndices :
        _profile is null ? [] : _categories[(int)_profile.Category].Indices;

    private void BuildCategories()
    {
        foreach (var card in _categories)
        {
            card.Text = card.AccessibleName = CategoryName(card.Kind);
            card.Click += (_, _) => Run(() => BrowseCategory(card.Kind));
            _gallery.Controls.Add(card);
        }
    }

    private void BrowseCategory(CharacterAssetKind? category)
    {
        _category = category;
        _expanded = true;
        _scroll.RestoreScrollPosition(0);
        UpdateFields(() => _name.Text = "");
        FilterLibrary(_profile?.Id, preservePreview: true);
    }

    private void NavigateLibrary()
    {
        if (!Adding && _expanded)
        {
            BrowseCategory(null);
            return;
        }
        _expanded = !_expanded;
        _revealPortrait = true;
        _scroll.RestoreScrollPosition(0);
        RefreshStudioLayout();
    }

    private void ArrangeCards()
    {
        _cards.Clear();
        var width = _gallery.Width;
        var height = _gallery.Height;
        var gap = Px(9);
        var home = AtHome;
        foreach (var card in _categories) card.Visible = home;
        if (home)
        {
            var top = Math.Min((height - gap) * 53 / 100, Math.Min(Px(185), (int)Math.Round(width / CategoryCard.CoverAspect)));
            var bottom = Math.Min(height - gap - top, Math.Min(Px(164), width / 2));
            var split = (width - gap) / 2;
            _categories[0].SetBounds(0, 0, width, top);
            _categories[1].SetBounds(0, top + gap, split, bottom);
            _categories[2].SetBounds(split + gap, top + gap, width - gap - split, bottom);
            return;
        }

        var indices = GalleryIndices;
        if (_revealPortrait) _page = Math.Max(0, Array.IndexOf(indices, _selectedIndex)) / _pageSize;
        _revealPortrait = false;
        _page = Math.Min(_page, Math.Max(0, indices.Length - 1) / _pageSize);
        var first = _page * _pageSize;
        _prev.Enabled = first > 0;
        _next.Enabled = first + _pageSize < indices.Length;
        gap = Px(_expanded ? 7 : 5);
        var rows = _pageSize / _columns;
        var pitch = _expanded ? Math.Min(Px(214), (height + gap) / rows) : height;
        for (var i = 0; i < _pageSize && first + i < indices.Length; i++)
        {
            var col = i % _columns;
            var x = col * (width + gap) / _columns;
            var right = (col + 1) * (width + gap) / _columns;
            _cards.Add((indices[first + i], new Rectangle(x, i / _columns * pitch,
                Math.Max(1, right - x - gap), Math.Max(1, pitch - gap))));
        }
    }

    private void NavigateCards(PortraitTile tile, KeyEventArgs e)
    {
        var step = e.KeyCode switch
        {
            Keys.Left => -1, Keys.Right => 1,
            Keys.Up => -_columns, Keys.Down => _columns,
            Keys.PageUp => -_pageSize, Keys.PageDown => _pageSize,
            _ => 0
        };
        var indices = GalleryIndices;
        if (step == 0 || indices.Length == 0) return;
        e.Handled = true;
        var target = Math.Clamp(Array.IndexOf(indices, tile.Index) + step, 0, indices.Length - 1);
        _page = target / _pageSize;
        UpdateGallery();
        _tiles[target % _pageSize].Focus();
    }

    private sealed class CategoryCard : Button
    {
        // The source scene's guide rectangle defines the crop, including the
        // lower edge through the torsos. The guide itself is not part of the SVG.
        internal const float CoverAspect = 4009f / 2056f;
        private Svg.SvgDocument? _cover;
        internal readonly CharacterAssetKind Kind;
        internal int[] Indices = [];

        internal CategoryCard(CharacterAssetKind kind)
        {
            Kind = kind;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint, true);
        }

        internal void Bind(int[] indices)
        {
            Indices = indices;
            var normal = Theme.Mix(Theme.Field, Tint, Theme.IsLight ? .06f : .045f);
            UiMotion.ConfigureButton(this, normal, Theme.Mix(normal, Tint, .12f),
                Theme.Mix(normal, Tint, .21f), false);
            AccessibleDescription = T(indices.Length == 1 ? "1 item" : $"{indices.Length} items", $"{indices.Length} 项");
            Invalidate();
        }

        private Color Tint => Kind switch
        {
            CharacterAssetKind.Weapon => Color.FromArgb(230, 160, 85),
            CharacterAssetKind.Misc => Color.FromArgb(130, 156, 229),
            _ => Color.FromArgb(59, 201, 178)
        };

        protected override void OnPaintBackground(PaintEventArgs e) =>
            e.Graphics.Clear(Parent?.BackColor ?? Theme.Panel);

        protected override void OnPaint(PaintEventArgs e)
        {
            // Opaque buttons skip the background pass, leaving the corners outside the path unpainted.
            if (GetStyle(ControlStyles.Opaque)) OnPaintBackground(e);

            int S(int n) => LogicalToDeviceUnits(n);
            if (Width < S(32) || Height < S(38)) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var wide = Kind == CharacterAssetKind.Character;
            var contrast = SystemInformation.HighContrast;
            var surface = contrast ? SystemColors.Control : BackColor;
            var tint = Enabled && !contrast ? Tint : surface;
            var lit = Theme.Mix(surface, tint, Theme.IsLight ? .32f : wide ? .54f : .36f);
            using var background = new LinearGradientBrush(ClientRectangle, surface, lit, 24f);
            using var outline = CardOutline(out var diagonal);
            g.FillPath(background, outline);

            var english = UiLocalization.CurrentLanguage == UiLanguage.English;
            using var title = english ? Theme.UiFont(wide ? 11 : 10, FontStyle.Bold)
                : new Font("Microsoft YaHei UI", wide ? 12 : 10.5f, FontStyle.Bold);
            using var count = english ? Theme.UiFont(8.5f) : new Font("Microsoft YaHei UI", 8f);
            var pad = Math.Min(S(wide ? 13 : 10), Width / 9);
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            var countY = pad + title.Height;
            var textWidth = Width - 2 * pad;
            var labelRight = pad + S(4) + Math.Max(
                TextRenderer.MeasureText(g, Text, title, Size.Empty, flags).Width,
                TextRenderer.MeasureText(g, AccessibleDescription, count, Size.Empty, flags).Width);
            var art = wide ? CharacterBounds(labelRight) : ItemBounds(labelRight, countY + count.Height, pad);
            if (art.Width > 0 && art.Height > 0)
                DrawCover(g, art, tint, wide, outline);

            var ink = Enabled ? Theme.Text : Theme.DisabledText;
            var muted = Enabled && !contrast ? Theme.Mix(surface, ink, .72f) : ink;
            TextRenderer.DrawText(g, Text, title, new Rectangle(pad, pad, textWidth, title.Height),
                Theme.ReadableText(surface, ink), flags | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, AccessibleDescription, count, new Rectangle(pad, countY, textWidth, count.Height),
                Theme.ReadableText(surface, muted), flags | TextFormatFlags.EndEllipsis);

            DrawRim(g, outline, diagonal, surface, tint);
        }

        private GraphicsPath CardOutline(out (PointF Start, PointF End) diagonal)
        {
            // A soft 45-degree cut echoes the folded corner of a collection card.
            var unit = DeviceDpi / 96f;
            var inset = MathF.Max(1f, MathF.Floor(unit));
            var right = Width - 1 - inset;
            var bottom = Height - 1 - inset;
            var radius = Math.Min((Theme.UsesRoundedCorners ? 13 : 9) * unit, Math.Min(right, bottom) / 5);
            var cut = Math.Min(18 * unit, Math.Min(right, bottom) / 3);
            var shoulder = Math.Min(5 * unit, cut / 3);
            var path = new GraphicsPath();
            path.AddArc(inset, inset, 2 * radius, 2 * radius, 180, 90);
            path.AddArc(right - cut - shoulder, inset, shoulder * 2, shoulder * 2, 270, 45);
            var start = path.GetLastPoint();
            var offset = cut - shoulder;
            diagonal = (start, new PointF(start.X + offset, start.Y + offset));
            path.AddArc(right - 2 * shoulder, inset + cut - shoulder, shoulder * 2, shoulder * 2, 315, 45);
            path.AddArc(right - 2 * radius, bottom - 2 * radius, 2 * radius, 2 * radius, 0, 90);
            path.AddArc(inset, bottom - 2 * radius, 2 * radius, 2 * radius, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void DrawRim(Graphics g, GraphicsPath outline, (PointF Start, PointF End) diagonal,
            Color surface, Color tint)
        {
            var focused = Focused && ShowFocusCues;
            var hot = Enabled && outline.IsVisible(PointToClient(MousePosition));
            var accent = Theme.ReadableUiColor(surface, tint);
            var highlight = Theme.IsLight ? Theme.Mix(tint, Color.Black, .40f) : Theme.Mix(tint, Color.White, .38f);
            using var bevel = new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(Enabled ? 145 : 40, highlight), Color.FromArgb(38, highlight), 90f);
            using var rim = new Pen(bevel, Math.Max(1f, DeviceDpi / 120f));
            if (SystemInformation.HighContrast || hot || focused)
            {
                rim.Color = SystemInformation.HighContrast ? SystemColors.ControlText : accent;
                rim.Width = (focused ? 2f : 1.3f) * DeviceDpi / 96f;
            }
            g.DrawPath(rim, outline);
            if (!Enabled || SystemInformation.HighContrast || focused) return;

            // Pick out only the straight section of the clipped corner.
            using var edge = new Pen(Color.FromArgb(hot ? 230 : 176, highlight), 2f * DeviceDpi / 96f)
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round
            };
            g.DrawLine(edge, diagonal.Start, diagonal.End);
        }

        private void DrawCover(Graphics g, RectangleF art, Color tint, bool wide, GraphicsPath outline)
        {
            if (_cover is null)
            {
                var name = Kind switch
                {
                    CharacterAssetKind.Weapon => "Weapon",
                    CharacterAssetKind.Misc => "Misc",
                    _ => "Pair"
                };
                using var stream = typeof(CharacterStudio).Assembly.GetManifestResourceStream($"CharacterStudio.{name}.svg");
                if (stream is null) return;
                _cover = Svg.SvgDocument.Open<Svg.SvgDocument>(stream, new Svg.SvgOptions());
            }

            var saved = g.Save();
            try
            {
                g.SetClip(outline, CombineMode.Intersect);
                if (Enabled && !SystemInformation.HighContrast)
                {
                    var diameter = art.Width * (wide ? .82f : 1.22f);
                    var cx = art.X + art.Width * (wide ? .58f : .56f);
                    var cy = art.Y + art.Height * (wide ? 1.02f : .95f);
                    using var halo = new LinearGradientBrush(ClientRectangle,
                        Color.FromArgb(74, tint), Color.FromArgb(0, tint), 65f);
                    g.FillEllipse(halo, cx - diameter / 2, cy - diameter / 2, diameter, diameter);
                }
                g.TranslateTransform(art.X, art.Y);
                _cover.Draw(g, art.Size);
                if (!Enabled)
                {
                    using var veil = new SolidBrush(Color.FromArgb(145, tint));
                    g.FillRectangle(veil, 0, 0, art.Width, art.Height);
                }
            }
            finally { g.Restore(saved); }
        }

        private RectangleF CharacterBounds(int labelRight)
        {
            // The hands occupy 20% to 92% of the guide. Anchor the crop to the lower edge.
            var width = Math.Min(Math.Min(Width, Height * CoverAspect), (Width - labelRight) / .73f);
            var height = width / CoverAspect;
            var x = Math.Max((Width - width) / 2, labelRight - width * .20f);
            return new RectangleF(x, Height - height, width, height);
        }

        private RectangleF ItemBounds(int labelRight, int labelBottom, int pad)
        {
            // The barrel and the book leave different amounts of room above the artwork.
            var weapon = Kind == CharacterAssetKind.Weapon;
            var aspect = weapon ? 1140f / 1368f : 1f;
            var inset = pad * .8f;
            var top = Height * (weapon ? .13f : .23f);
            var room = Width * (weapon ? .74f : .50f) - labelRight;
            var maxOverlap = Math.Min(pad * (weapon ? 2f : 1f), Height * (weapon ? .18f : .09f));
            top = Math.Max(top, labelBottom - Math.Clamp(room, -pad * .25f, maxOverlap));
            var width = Math.Min(Width - 2 * inset, (Height - top - inset) * aspect);
            var height = width / aspect;
            return new RectangleF((Width - width) * .65f, Height - height - inset, width, height);
        }
    }
}
