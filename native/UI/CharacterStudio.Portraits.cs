using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed partial class CharacterStudio
{
    private readonly System.Windows.Forms.Timer _portraitTimer = new() { Interval = 20 };
    private readonly Dictionary<(string Id, bool Skin), Bitmap?> _portraits = [];
    private readonly List<PortraitTile> _tiles = [];

    private void ChangePage(int delta)
    {
        var next = Math.Clamp(_page + delta, 0, Math.Max(0, GalleryIndices.Length - 1) / _pageSize);
        if (_page == next) return;
        _page = next;
        UpdateGallery();
    }

    private void UpdateGallery()
    {
        ArrangeCards();
        var count = _cards.Count;
        var load = false;
        for (var i = 0; i < Math.Max(_tiles.Count, count); i++)
        {
            if (i == _tiles.Count)
            {
                var tile = new PortraitTile();
                tile.Click += (_, _) => Run(() => ChoosePortrait(tile.Index));
                tile.DragRequested += () => Run(() =>
                {
                    if (Adding) return;
                    if (_expanded)
                    {
                        var entry = _matches[tile.Index];
                        tile.DoDragDrop(new CharacterPlacement(entry.Id, -1, SkinFrame(entry)), DragDropEffects.Copy);
                        return;
                    }
                    ChoosePortrait(tile.Index);
                    DragPlacement(this);
                });
                tile.MouseWheel += (_, e) =>
                {
                    if (GalleryIndices.Length <= _pageSize) return;
                    if (e is HandledMouseEventArgs handled) handled.Handled = true;
                    ChangePage(-Math.Sign(e.Delta));
                };
                tile.KeyDown += (_, e) => NavigateCards(tile, e);
                _tiles.Add(tile);
                _gallery.Controls.Add(tile);
            }
            var button = _tiles[i];
            button.Visible = i < count;
            if (i >= count) { button.Portrait = null; continue; }
            var (index, bounds) = _cards[i];
            var entry = _matches[index];
            button.Bounds = bounds;
            button.Index = index;
            button.Skin = _expanded;
            button.Character = entry.Category == CharacterAssetKind.Character;
            button.Selected = index == _selectedIndex;
            button.AccessibleName = entry.Name;
            button.AccessibleDescription = button.Selected ? T("Selected", "已选中") : "";
            button.Text = entry.Name;
            _tips.SetToolTip(button, Adding ? entry.Name : T($"{entry.Name} · Drag to stage", $"{entry.Name} · 拖到舞台"));
            if (!_portraits.TryGetValue((entry.Id, _expanded), out var portrait)) load = true;
            button.Portrait = portrait;
            button.Invalidate();
        }
        _portraitTimer.Enabled = load && Visible && IsHandleCreated;
    }

    private static int SkinFrame(CharacterProfile profile)
    {
        var frames = profile.Parts[CharacterRigBuilder.PrimaryPart(profile)].Frames;
        if (profile.Category == CharacterAssetKind.Weapon)
        {
            var whole = Array.FindIndex(frames, f => f.Label.Contains("整枪", StringComparison.Ordinal) ||
                f.Label.EndsWith("full", StringComparison.OrdinalIgnoreCase));
            if (whole >= 0) return whole;
        }
        return Math.Max(0, Array.FindIndex(frames, f => f.Angle == 0));
    }

    // Only decode visible entries, one at a time between UI messages. The
    // selected project is already open and can supply its portrait directly.
    private void LoadNextPortrait()
    {
        _portraitTimer.Stop();
        if (!Visible || IsDisposed) return;
        foreach (var tile in _tiles)
        {
            if (!tile.Visible || (uint)tile.Index >= _matches.Length) continue;
            var entry = _matches[tile.Index];
            var key = (entry.Id, tile.Skin);
            if (_portraits.ContainsKey(key)) continue;
            Bitmap? portrait = null;
            VectorProject? temp = null;
            try
            {
                var selected = _profile?.Id == entry.Id;
                var project = Adding ? _source! : selected ? _previewProject! : (temp = VectorProject.CreateEmpty());
                var profile = selected ? _profile! : Adding ? entry : CharacterLibraryStore.Import(project, entry.Id);
                if (tile.Skin || !tile.Character)
                {
                    var skin = CharacterRigBuilder.CreateDraft(project, profile, -1);
                    portrait = RenderArtwork(project, skin, SkinFrame(profile), Px(tile.Skin ? 320 : 144),
                        definitions: profile.Definitions(project));
                }
                else
                {
                    var part = profile.Parts.FirstOrDefault(p => p.Name is "头" or "头部" ||
                        p.Name.Equals("head", StringComparison.OrdinalIgnoreCase)) ?? profile.Parts[CharacterRigBuilder.PrimaryPart(profile)];
                    var source = part.Frames.FirstOrDefault(f => f.Angle == 0) ?? part.Frames[0];
                    var symbol = source.Stack?.Symbol ?? project.DrawingObjects.First(s => s.Id == source.SymbolId);
                    portrait = RenderArtwork(project, symbol, source.Frame, Px(144), draftSymbol: source.Stack != null);
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Error("Character portrait", error);
            }
            finally
            {
                if (temp is not null) ProjectTemporaryResources.DiscardUnopenedImport(temp.Id);
            }
            if (_portraits.Count >= Math.Max(24, _cards.Count))
            {
                var stale = _portraits.Keys.First(k => k.Skin != _expanded ||
                    !_cards.Any(card => _matches[card.Index].Id == k.Id));
                _portraits.Remove(stale, out var bitmap);
                bitmap?.Dispose();
            }
            _portraits[key] = portrait;
            tile.Portrait = portrait;
            tile.Invalidate();
            _portraitTimer.Start();
            break;
        }
    }

    private void ClearPortraits()
    {
        _portraitTimer.Stop();
        foreach (var tile in _tiles) tile.Portrait = null;
        foreach (var image in _portraits.Values) image?.Dispose();
        _portraits.Clear();
    }

    private sealed class PortraitTile : Button
    {
        internal Image? Portrait;
        internal int Index;
        internal bool Selected, Skin, Character;
        internal event Action? DragRequested;
        private Point? _start;

        internal PortraitTile()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
            Font = Theme.UiFont(8.5f);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
        }

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown || base.IsInputKey(keyData);

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _start = e.Button == MouseButtons.Left ? e.Location : null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Capture || e.Button != MouseButtons.Left || _start is not { } p ||
                Math.Abs(p.X - e.X) + Math.Abs(p.Y - e.Y) < SystemInformation.DragSize.Width) return;
            _start = null;
            Capture = false;
            DragRequested?.Invoke();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) _start = null;
            base.OnMouseCaptureChanged(e);
        }

        private void PaintSkin(Graphics g, Color color, Color accent, bool hot)
        {
            int S(int n) => LogicalToDeviceUnits(n);
            var glow = Selected || hot ? accent : Theme.Text;
            var stroke = Selected ? accent : hot ? Theme.BorderHover : Theme.Mix(color, Theme.Text, .1f);
            using var background = new LinearGradientBrush(ClientRectangle,
                Theme.Mix(color, glow, Selected ? .22f : .07f), color, 90f);
            using var border = new Pen(stroke, S(1));
            Theme.PaintUiSurface(g, background, border, ClientRectangle);

            var labelTop = Height - Font.Height - S(7);
            var artwork = new Rectangle(S(6), S(6), Width - S(12), labelTop - S(11));
            if (artwork.Height > 0 && artwork.Width > 0)
            {
                if (Character)
                {
                    var pedestal = new Rectangle(Width / 6, artwork.Bottom - S(5), Width * 2 / 3, S(9));
                    using var baseFill = new SolidBrush(Color.FromArgb(22, glow));
                    using var rim = new Pen(Color.FromArgb(Selected ? 145 : 55, glow), S(1));
                    g.FillEllipse(baseFill, pedestal);
                    g.DrawEllipse(rim, pedestal);
                }
                if (Portrait != null) CharacterFrameStrip.DrawFitted(g, Portrait, artwork);
                else SvgIcons.Draw(g, SvgIconKind.CharacterStudio, artwork, Theme.Muted);
            }

            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            using var nameFont = Theme.UiFont(9f, FontStyle.Bold);
            TextRenderer.DrawText(g, Text, nameFont, new Rectangle(S(4), labelTop, Width - S(8), nameFont.Height),
                Theme.ReadableText(color, Selected ? Theme.AccentLabel : Theme.Text), flags);
            if (!Selected) return;
            var badge = new Rectangle(Width - S(19), S(4), S(15), S(15));
            using var badgeFill = new SolidBrush(Theme.Accent);
            using var check = new Pen(Theme.AccentText, S(2)) { LineJoin = LineJoin.Round };
            g.FillEllipse(badgeFill, badge);
            g.DrawLines(check, new Point[] { new(badge.X + S(3), badge.Y + S(7)),
                new(badge.X + S(6), badge.Y + S(10)), new(badge.X + S(12), badge.Y + S(4)) });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int S(int n) => LogicalToDeviceUnits(n);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var hot = ClientRectangle.Contains(PointToClient(MousePosition));
            var color = Selected ? Theme.AccentSurface : hot ? Theme.FieldHover : Theme.Field;
            var accent = Theme.ReadableUiColor(color, Theme.Accent);
            if (Width < S(14) || Height < S(22)) return;
            if (Skin)
            {
                PaintSkin(g, color, accent, hot);
                if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(g, ClientRectangle, accent, color);
                return;
            }
            using var fill = new LinearGradientBrush(ClientRectangle,
                Theme.Mix(color, Selected ? accent : Theme.Text, Selected ? .13f : .04f), color, 90f);
            using var edge = new Pen(Selected ? accent : hot ? Theme.BorderHover : Theme.Mix(color, Theme.Text, .08f), S(1));
            Theme.PaintUiSurface(g, fill, edge, ClientRectangle);
            var caption = new Rectangle(S(2), Height - Font.Height - S(5), Width - S(4), Font.Height);
            var image = new Rectangle(S(5), S(5), Width - S(10), caption.Top - S(7));
            if (Portrait != null) CharacterFrameStrip.DrawFitted(g, Portrait, image);
            else if (image.Height > 0) SvgIcons.Draw(g, SvgIconKind.CharacterStudio, image, Theme.Muted);
            TextRenderer.DrawText(g, Text, Font, caption, Selected ? Theme.AccentLabel : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Selected)
            {
                using var pin = new SolidBrush(accent);
                g.FillRectangle(pin, S(3), Height - S(2), Width - S(6), S(2));
            }
            if (Focused && ShowFocusCues) Theme.DrawKeyboardFocus(g, ClientRectangle, accent, color);
        }
    }
}
