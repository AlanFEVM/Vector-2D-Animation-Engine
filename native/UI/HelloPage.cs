using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed class HelloPage : UserControl
{
    private readonly ShortcutProfileRecord _profile;
    private readonly ThemedScrollPanel _viewport = new()
    {
        Dock = DockStyle.Fill, AccessibleName = "Hello", AccessibleDescription = ""
    };
    private readonly Surface _content = new() { Margin = Padding.Empty };
    private readonly Button _create;
    private readonly Button _open;
    private readonly Button[] _recent;
    private readonly Button _notes;
    private readonly ToolTip _tips = new();
    private readonly Label? _summary;
    private readonly ReleaseNoteEntry? _release = ReleaseNotesCatalog.Entries.FirstOrDefault();
    private Rectangle _projectsBounds;
    private Rectangle _releaseBounds;
    private const TextFormatFlags Line = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
        | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    private static Color Canvas => Theme.Panel;
    private static Color Accent => Theme.ReadableText(Canvas, Theme.Accent);
    private static Font Face(float size, FontStyle style = FontStyle.Regular) =>
        UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese
            ? new Font("Microsoft YaHei UI", size, style) : Theme.UiFont(size, style);

    public event Action? NewRequested;
    public event Action? OpenRequested;
    public event Action<string>? RecentRequested;
    public event Action? NotesRequested;
    public event Action? CloseRequested;

    public HelloPage(ApplicationSettings settings, Control mark)
    {
        Padding = new Padding(1);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Canvas;
        AccessibleName = "Hello";
        _profile = ShortcutProfiles.ResolveProfile(settings.ActiveShortcutProfileId, settings.CustomShortcutProfiles);
        _create = new ProjectButton("New Project", SvgIconKind.Add,
            ShortcutProfiles.FormatCommandGestures(_profile, ShortcutCommandIds.NewProject));
        _open = new ProjectButton("Open Project", SvgIconKind.Open,
            ShortcutProfiles.FormatCommandGestures(_profile, ShortcutCommandIds.OpenProject));
        _create.Click += (_, _) => NewRequested?.Invoke();
        _open.Click += (_, _) => OpenRequested?.Invoke();
        _content.Controls.AddRange([_create, _open]);
        _create.TabIndex = 0;
        _open.TabIndex = 1;
        Theme.StyleToolTip(_tips);
        _recent = settings.RecentProjectPaths.Select(path =>
        {
            var row = new ProjectButton(Path.GetFileName(path), SvgIconKind.Folder, path);
            row.Click += (_, _) => RecentRequested?.Invoke(path);
            _tips.SetToolTip(row, path);
            _content.Controls.Add(row);
            return (Button)row;
        }).ToArray();
        if (_release is { } release)
        {
            _summary = new Label
            {
                Font = Face(10.8f),
                ForeColor = Theme.ReadableText(Canvas, Theme.Mix(Theme.Text, Theme.Muted, .62f)),
                AccessibleName = $"{UiLocalization.T("Release highlights")}  {release.Version}",
                UseCompatibleTextRendering = true
            };
            UiLocalization.SetDataText(_summary, () => release.ContentFor(UiLocalization.CurrentLanguage).Summary);
            _summary.TextChanged += (_, _) => LayoutContent();
            _content.Controls.Add(_summary);
        }
        _notes = new ProjectButton("View release notes", SvgIconKind.ChevronRight, "");
        _notes.Click += (_, _) => NotesRequested?.Invoke();
        _content.Controls.Add(_notes);
        _content.Paint += PaintContent;
        _viewport.Content.Controls.Add(_content);

        var header = new Surface { Dock = DockStyle.Top, BackColor = Theme.Top };
        var close = new SvgIconButton(SvgIconKind.Close)
        {
            AccessibleName = UiLocalization.T("Close"), Cursor = Cursors.Hand
        };
        Theme.StyleToolbarButton(close);
        close.Click += (_, _) => CloseRequested?.Invoke();
        _tips.SetToolTip(close, $"{UiLocalization.T("Enter workspace")} (Esc)");
        mark.BackColor = header.BackColor;
        header.Controls.AddRange([mark, close]);
        header.Paint += (_, e) =>
        {
            using var font = Theme.UiFont(10, FontStyle.Bold);
            var brand = header.Width < Px(440) ? "Vector 2D" : "Vector 2D Animation Engine";
            var right = close.Left - Px(12);
            if (header.Width >= Px(560))
            {
                using var hint = Face(9.5f);
                TextRenderer.DrawText(e.Graphics, $"{UiLocalization.T("Enter workspace")}    Esc", hint,
                    new Rectangle(right - Px(184), 0, Px(184), header.Height), Theme.Muted, Line | TextFormatFlags.Right);
                right -= Px(184);
            }
            TextRenderer.DrawText(e.Graphics, $"{brand}    v{ReleaseNotesCatalog.CurrentVersion}", font,
                new Rectangle(mark.Right, 0, Math.Max(0, right - mark.Right), header.Height), Theme.Text, Line);
            using var rule = new Pen(Theme.Border);
            e.Graphics.DrawLine(rule, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        Controls.AddRange([_viewport, header]);
        void SizeChrome()
        {
            header.Height = Px(48);
            mark.SetBounds(Px(10), 0, Px(44), header.Height - 1);
            close.SetBounds(header.Width - Px(42), Px(8), Px(32), Px(32));
        }
        header.Resize += (_, _) => SizeChrome();
        SizeChrome();
        DpiChangedAfterParent += (_, _) => { SizeChrome(); LayoutContent(); };
        _viewport.ClientSizeChanged += (_, _) => LayoutContent();
        LayoutContent();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var border = new Pen(Theme.BorderHover);
        e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    public void SelectNewProject() => _create.Focus();

    public bool HandleShortcut(Keys key)
    {
        switch (ShortcutProfiles.ResolveWorkbenchKey(_profile, key))
        {
            case Keys.Escape: CloseRequested?.Invoke(); return true;
            case Keys.Control | Keys.N: _create.PerformClick(); return true;
            case Keys.Control | Keys.O: _open.PerformClick(); return true;
            default: return false;
        }
    }

    private int Px(int units) => (int)Math.Round(units * DeviceDpi / 96f);

    private void LayoutContent()
    {
        var view = _viewport.ClientSize;
        var margin = Px(view.Width < Px(720) ? 18 : 36);
        var width = Math.Max(Px(264), view.Width - 2 * margin);
        var stacked = width < Px(628);
        var compact = view.Height < Px(436) || stacked;
        var gap = Math.Min(width / 14, Px(56));
        var left = stacked ? width : (int)((width - gap) * .54);
        var rowHeight = Px(compact ? 45 : 62);
        var heading = Px(compact ? 40 : 52);
        var listHeight = heading + ApplicationSettings.RecentProjectLimit * rowHeight;
        var buttonHeight = Px(compact ? 40 : 46);
        var buttonWidth = stacked ? Math.Min(Px(192), (width - Px(12)) / 2)
            : Math.Clamp((int)(width * .235), Px(146), Px(204));
        var bannerHeight = Px(compact ? 94 : 132);
        var buttonY = stacked ? Px(96) : (bannerHeight - buttonHeight) / 2;
        var start = stacked ? 0 : width - buttonWidth * 2 - Px(12);
        _create.SetBounds(start, buttonY, buttonWidth, buttonHeight);
        _open.SetBounds(_create.Right + Px(12), buttonY, buttonWidth, buttonHeight);

        var sectionY = (stacked ? _open.Bottom + Px(20) : bannerHeight) + Px(compact ? 10 : 18);
        var notesX = stacked ? 0 : left + gap;
        _releaseBounds = new Rectangle(notesX, sectionY, width - notesX, heading);
        var notesY = _releaseBounds.Bottom;
        if (_summary is not null)
        {
            var h = _summary.GetPreferredSize(new Size(_releaseBounds.Width, 0)).Height;
            _summary.SetBounds(notesX, notesY + Px(compact ? 36 : 46), _releaseBounds.Width, h);
            notesY = _summary.Bottom + Px(compact ? 6 : 14);
        }
        _notes.SetBounds(notesX, notesY, Px(188), Px(36));
        var listY = stacked ? _notes.Bottom + Px(16) : sectionY;
        _projectsBounds = new Rectangle(0, listY, left, listHeight);
        for (var i = 0; i < _recent.Length; i++)
            _recent[i].SetBounds(0, listY + heading + i * rowHeight, left, rowHeight - Px(2));

        var height = Math.Max(_notes.Bottom, _projectsBounds.Bottom) + Px(compact ? 8 : 24);
        _content.SetBounds(margin, 0, width, height);
        _content.Invalidate();
    }

    private static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(2 * radius, Math.Min(r.Width, r.Height));
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void PaintContent(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var notes = _releaseBounds;
        var history = _projectsBounds with { Height = notes.Height };
        var compact = notes.Height < Px(45);
        var stacked = notes.Left == 0;
        var introWidth = stacked ? _content.Width : _create.Left - Px(16);
        using var title = Theme.UiFont(compact ? 26 : 32, FontStyle.Bold);
        using var subtitle = Face(compact ? 10 : 11);
        using var heading = Face(13, FontStyle.Bold);
        using var body = Face(10);
        using var label = Face(11, FontStyle.Bold);
        using var rule = new Pen(Theme.Border);
        var titleBox = new Rectangle(0, Px(stacked ? 4 : compact ? 6 : 18), introWidth, Px(compact ? 44 : 56));
        TextRenderer.DrawText(g, "Hello", title, titleBox, Theme.Text, Line);
        var dot = TextRenderer.MeasureText(g, "Hello", title, titleBox.Size, Line).Width;
        TextRenderer.DrawText(g, ".", title, titleBox with { X = dot }, Accent, Line);
        TextRenderer.DrawText(g, UiLocalization.T("Start a project or pick one from your history."), subtitle,
            new Rectangle(0, titleBox.Bottom + Px(2), introWidth, Px(42)), Theme.Muted,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        var divider = notes.Top - Px(compact ? 10 : 18);
        g.DrawLine(rule, 0, divider, _content.Width, divider);
        if (!stacked)
        {
            var middle = (history.Right + notes.Left) / 2;
            g.DrawLine(rule, middle, notes.Top + Px(10), middle, Math.Max(_projectsBounds.Bottom, _notes.Bottom));
        }
        TextRenderer.DrawText(g, UiLocalization.T("Project history"), heading, history, Theme.Text, Line);
        TextRenderer.DrawText(g, UiLocalization.T("Release highlights"), heading, notes, Theme.Text, Line);
        if (_release is { } release)
        {
            var date = release.ReleaseDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var metadata = new Rectangle(notes.Left, notes.Bottom + Px(3), notes.Width, Px(24));
            using var versionFont = Theme.UiFont(10.5f, FontStyle.Bold);
            var version = $"v{release.Version}";
            TextRenderer.DrawText(g, version, versionFont, metadata, Accent, Line);
            var x = notes.Left + TextRenderer.MeasureText(g, version, versionFont).Width + Px(10);
            TextRenderer.DrawText(g, date, body, metadata with { X = x, Width = notes.Right - x }, Theme.Muted, Line);
        }
        if (_recent.Length != 0) return;

        var empty = Rectangle.FromLTRB(0, history.Bottom + Px(4), history.Right, _projectsBounds.Bottom);
        using var panel = Round(empty, Px(8));
        using var wash = new SolidBrush(Theme.Mix(Canvas, Theme.App, .55f));
        g.FillPath(wash, panel);
        var cy = empty.Top + empty.Height / 2;
        var folder = new Rectangle(empty.Width / 2 - Px(20), cy - Px(48), Px(40), Px(40));
        SvgIcons.Draw(g, SvgIconKind.Folder, folder, Theme.Muted);
        TextRenderer.DrawText(g, UiLocalization.T("No project history yet"), label,
            new Rectangle(0, cy, empty.Width, Px(27)), Theme.Text, Line | TextFormatFlags.HorizontalCenter);
        var detail = string.Format(UiLocalization.T("This list keeps your last {0} projects on this device."), ApplicationSettings.RecentProjectLimit);
        TextRenderer.DrawText(g, detail, body, new Rectangle(Px(12), cy + Px(32), empty.Width - Px(24), Px(54)),
            Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _summary?.Font.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class Surface : Panel
    {
        public Surface() => DoubleBuffered = ResizeRedraw = true;
    }

    private sealed class ProjectButton : Button
    {
        private readonly SvgIconKind _icon;
        private readonly string _detail;

        public ProjectButton(string title, SvgIconKind icon, string detail)
        {
            _icon = icon;
            _detail = detail;
            Text = AccessibleName = icon == SvgIconKind.Folder ? title : UiLocalization.T(title);
            AccessibleDescription = detail;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            DoubleBuffered = ResizeRedraw = true;
            FlatStyle = FlatStyle.Flat;
            if (icon == SvgIconKind.Add) Theme.StylePrimaryButton(this);
            else if (icon == SvgIconKind.Open) Theme.StyleStandardButton(this);
            else Theme.StyleToolbarButton(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int Px(int units) => (int)Math.Round(units * DeviceDpi / 96f);
            var row = _icon == SvgIconKind.Folder;
            var link = _icon == SvgIconKind.ChevronRight;
            var primary = _icon == SvgIconKind.Add;
            var surface = Enabled ? BackColor : Theme.DisabledSurface;
            var ink = Theme.ReadableText(surface, Enabled ? ForeColor : Theme.DisabledText);
            var hover = UiMotion.HoverProgress(this);
            g.Clear(Canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (link)
            {
                using var font = Face(10, FontStyle.Bold);
                var color = Theme.Mix(Accent, Theme.Text, hover * .6f);
                TextRenderer.DrawText(g, Text, font, ClientRectangle, color, Line);
                var x = TextRenderer.MeasureText(g, Text, font, Size, Line).Width + Px(8) + (int)(hover * Px(5));
                var y = Height / 2;
                using var arrow = new Pen(color, Px(2)) { LineJoin = LineJoin.Round };
                g.DrawLine(arrow, x, y, x + Px(14), y);
                g.DrawLines(arrow, new Point[] { new(x + Px(9), y - Px(5)), new(x + Px(14), y), new(x + Px(9), y + Px(5)) });
            }
            else
            {
                using var shape = Round(new Rectangle(0, 0, Width - 1, Height - 1), Px(7));
                using var fill = new SolidBrush(surface);
                g.FillPath(fill, shape);
                if (!row && !primary)
                {
                    using var border = new Pen(Theme.ControlOutline);
                    g.DrawPath(border, shape);
                }
                var size = Px(row ? 25 : 24) + (int)(hover * Px(3));
                using var label = Face(row ? 10.5f : Width < Px(134) ? 9.5f : 11, FontStyle.Bold);
                using var hint = Face(9);
                var titleWidth = TextRenderer.MeasureText(g, Text, label, Size, Line).Width;
                var detailWidth = !row ? TextRenderer.MeasureText(g, _detail, hint, Size, Line).Width : 0;
                var showKey = !row && Width >= titleWidth + detailWidth + Px(74);
                var start = row ? Px(23) : showKey ? Px(26)
                    : Math.Max(Px(14), (Width - titleWidth - Px(6)) / 2);
                if (row)
                {
                    using var tile = Round(new Rectangle(Px(3), (Height - Px(40)) / 2, Px(40), Px(40)), Px(10));
                    using var tint = new SolidBrush(Theme.Mix(surface, Theme.Text, .06f));
                    g.FillPath(tint, tile);
                }
                SvgIcons.Draw(g, _icon == SvgIconKind.Open ? SvgIconKind.Folder : _icon,
                    new Rectangle(start - size / 2, (Height - size) / 2, size, size),
                    row ? Theme.ReadableText(surface, Theme.Muted) : ink);
                var box = Rectangle.FromLTRB(row ? Px(56) : start + Px(18), 0, Width - Px(6), Height);
                var detail = box;
                if (row)
                {
                    box.Height = Height / 2;
                    box.Y = Px(2);
                    detail.Y = Height / 2 - Px(1);
                    detail.Height = Height / 2;
                }
                else if (showKey)
                {
                    detail.Width -= Px(10);
                    box.Width -= detailWidth + Px(16);
                }
                TextRenderer.DrawText(g, Text, label, box, ink, Line);
                if (row || showKey)
                    TextRenderer.DrawText(g, _detail, hint, detail,
                        Theme.ReadableText(surface, row ? Theme.Muted : Theme.Mix(surface, ink, .76f)),
                        row ? (Line & ~TextFormatFlags.EndEllipsis) | TextFormatFlags.PathEllipsis : Line | TextFormatFlags.Right);
            }
            if (Focused && ShowFocusCues)
                Theme.DrawKeyboardFocus(g, Rectangle.Inflate(ClientRectangle, -4, -4), link ? Accent : ink, surface);
        }
    }
}
