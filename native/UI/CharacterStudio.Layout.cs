using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal sealed partial class CharacterStudio
{
    internal event Action? BrowseAssets;
    private readonly ThemedScrollPanel _scroll = new()
    {
        Dock = DockStyle.Fill, IsInspectorPage = true, ScrollOverClosedSelectors = true,
        ShowScrollBar = true, ContentPadding = new Padding(0, 0, 2, 0)
    };
    private readonly Panel _body = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Panel _footer = new() { Dock = DockStyle.Bottom };
    private readonly Label _title = PluginUi.Caption("");
    private readonly Label _current = PluginUi.Caption("");
    private readonly Label _count = PluginUi.Caption("");
    private readonly Label _emptySearch = PluginUi.Caption(T("No matching assets", "没有匹配的素材"));
    private readonly ToolTip _tips = new();
    private readonly Button _expand = new();
    private readonly SvgIconButton _import = new(SvgIconKind.Open);
    private readonly SvgIconButton _prev = new(SvgIconKind.ChevronLeft);
    private readonly SvgIconButton _next = new(SvgIconKind.ChevronRight);
    private readonly DropTargetButton _drop = new();
    private readonly Panel _gallery = new();
    private bool _expanded, _arranging, _revealPortrait;
    private int _page, _pageSize = 1, _columns = 1;

    private void BuildStudioLayout()
    {
        Theme.StyleToolTip(_tips);
        _title.Dock = _current.Dock = _count.Dock = _summary.Dock = _emptySearch.Dock = DockStyle.None;
        InspectorModuleStyle.StylePageTitle(_title);
        _count.TextAlign = _emptySearch.TextAlign = ContentAlignment.MiddleCenter;
        _count.BackColor = Theme.AccentSurface;
        _count.ForeColor = Theme.AccentLabel;
        _current.Font = Theme.UiFont(10f, FontStyle.Bold);
        _current.AutoEllipsis = true;
        _current.UseMnemonic = false;
        _summary.TextAlign = ContentAlignment.MiddleLeft;
        _summary.ForeColor = Theme.AccentLabel;
        _summary.Font = Theme.UiFont(8.5f, FontStyle.Bold);
        _dial.Font = _strip.Font = _count.Font = Theme.UiFont(8.5f);
        _slider.AccessibleName = _number.AccessibleName = T("Frame", "帧");
        _menu.AccessibleName = T("Manage character", "管理角色");
        _tips.SetToolTip(_menu, _menu.AccessibleName);
        Theme.StylePrimaryButton(_insert);
        Icon(_import, T("Import character pack", "导入角色包"), OtherAction);
        Icon(_prev, T("Previous page", "上一页"), () => ChangePage(-1));
        Icon(_next, T("Next page", "下一页"), () => ChangePage(1));
        Theme.StyleButton(_expand);
        _expand.Click += (_, _) => Run(NavigateLibrary);
        _drop.Click += (_, _) => { if (!Adding) Run(ToggleAdding); else BrowseAssets?.Invoke(); };
        _gallery.MouseWheel += (_, e) =>
        {
            if (GalleryIndices.Length <= _pageSize) return;
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
            ChangePage(-Math.Sign(e.Delta));
        };
        BuildCategories();
        _portraitTimer.Tick += (_, _) => LoadNextPortrait();
        DpiChangedAfterParent += (_, _) =>
        {
            ClearPortraits();
            RefreshStudioLayout();
        };
        _body.Controls.AddRange([_title, _count, _add, _import, _name, _expand, _prev, _next, _gallery,
            _current, _parts, _menu, _dial, _summary, _slider, _number, _strip, _emptySearch, _drop]);
        _footer.Controls.AddRange([_other, _insert]);
        _scroll.Content.Controls.Add(_body);
        Controls.Add(_scroll);
        Controls.Add(_footer);
        _body.SizeChanged += (_, _) => LayoutStudio();
        _footer.SizeChanged += (_, _) => LayoutStudio();
        VisibleChanged += (_, _) =>
        {
            if (!Visible) _portraitTimer.Stop();
            else RefreshStudioLayout();
        };
        _body.Paint += (_, e) =>
        {
            if (!_dial.Visible) return;
            using var divider = new Pen(Theme.Mix(Theme.Panel, Theme.Text, 0.13f));
            var y = _current.Top - Px(6);
            e.Graphics.DrawLine(divider, 0, y, _body.Width, y);
        };

        void Icon(SvgIconButton button, string name, Action action)
        {
            button.AccessibleName = name;
            _tips.SetToolTip(button, name);
            Theme.StyleToolbarButton(button);
            button.Click += (_, _) => Run(action);
        }
    }

    private int Px(int units) => LogicalToDeviceUnits(units);

    private void RefreshStudioLayout()
    {
        var empty = _entries.Length == 0;
        var ready = _draft is not null && !_expanded;
        _title.Text = Adding ? T("Add assets", "添加素材") : AtHome ? T("My skins", "我的皮肤") :
            _expanded && _category is null ? T("Results", "搜索结果") :
            CategoryName(_category ?? _profile?.Category ?? CharacterAssetKind.Character);
        _tips.SetToolTip(_dial, Adding ? T("Drag the ring to turn", "拖动外环转向")
            : T("Drag the ring to turn. Drag the character onto the stage.", "拖动外环转向，拖动中间的角色放到舞台"));
        _tips.SetToolTip(_strip, Adding ? T("Pick a frame", "点选帧") :
            T("Pick a frame or drag it to the stage", "点选帧，或拖到舞台"));
        _count.Text = (_expanded || Adding ? _matches.Length : GalleryIndices.Length).ToString();
        _add.Text = Adding ? T("Cancel", "取消") : T("+ Add", "＋ 添加");
        _drop.Intake = Adding;
        _drop.AccessibleName = Adding ? T("Open assets", "打开素材库") : _category is { } kind
            ? T($"Add {CategoryName(kind)}", $"添加{CategoryName(kind)}") : T("Add assets", "添加素材");
        _drop.Invalidate();
        var addPart = AcceptsSelection && _profile?.Category == CharacterAssetKind.Character;
        _other.Text = !Adding ? T("Import pack", "导入角色包") : addPart ? T("+ Add part", "＋ 添加部件") : _entries.Length > 1
            ? T("Save all", "全部保存") : T("Use stage selection", "读取舞台选区");
        _other.Visible = Adding && (empty || ready && (addPart || _entries.Length > 1));
        _insert.Visible = ready;
        _footer.Visible = empty && Adding || ready;
        _footer.Height = Px(45);
        _expand.Text = Adding ? _expanded ? T("Frames", "选帧") : T("Review", "总览")
            : _expanded ? T("Home", "首页") : T("Back", "返回");
        _expand.AccessibleName = _expand.Text;
        _tips.SetToolTip(_expand, _expand.AccessibleName);
        _body.MinimumSize = new Size(0, Px(AtHome ? 296 : _expanded ? 310 : ready ? 300 : 262));
        LayoutStudio();
        _body.Invalidate();
    }

    private void LayoutStudio()
    {
        if (_arranging || _body.Width <= 0 || IsDisposed || Disposing) return;
        _arranging = true;
        _body.SuspendLayout();
        try
        {
            var w = _body.Width;
            var h = _body.Height;
            var compact = h < Px(378) && !_expanded && _draft is not null;
            var gap = Px(compact ? 4 : 6);
            var button = Px(compact ? 26 : 29);
            var empty = _entries.Length == 0;
            var ready = _draft is not null && !_expanded;
            var importing = !Adding;
            var right = w - (importing ? button + gap : 0);
            var addWidth = Px(65);
            var title = Math.Min(TextRenderer.MeasureText(_title.Text, _title.Font).Width + Px(3), right - addWidth - gap);
            Position(_title, 0, 0, title, button);
            Position(_count, title + Px(3), Px(6), Px(30), Px(20), !empty && title + Px(38) < right - addWidth);
            Position(_import, w - button, 0, button, button, importing);
            Position(_add, right - addWidth, 0, addWidth, button);
            var y = button + gap;
            var home = AtHome;
            var emptyCategory = _expanded && _category != null && _matches.Length == 0 && string.IsNullOrWhiteSpace(_name.Text);
            _columns = Math.Clamp((w + gap) / Px(_expanded ? 92 : compact ? 50 : 62), 1, 8);
            var space = h - y - button - gap;
            var rowHeight = _expanded ? space : Math.Clamp(h / 6, Px(compact ? 54 : 67), Px(88));
            var rows = _expanded ? Math.Clamp((GalleryIndices.Length + _columns - 1) / _columns, 1, Math.Max(1, space / Px(123))) : 1;
            if (_pageSize != _columns * rows) _revealPortrait = true;
            _pageSize = _columns * rows;
            var paged = GalleryIndices.Length > _pageSize;
            var modeWidth = Px(UiLocalization.CurrentLanguage == UiLanguage.English ? 62 : 51);
            var navWidth = Math.Min(button, Math.Max(Px(20), (w - modeWidth - 3 * gap - Px(65)) / 2));
            var nav = paged ? 2 * (navWidth + gap) : 0;
            var modeLeft = w - modeWidth;
            Position(_name, 0, y, home ? w : modeLeft - nav - gap, button, !empty || _expanded);
            Position(_expand, modeLeft, y, modeWidth, button, !home && (!empty || _expanded));
            Position(_prev, modeLeft - nav, y, navWidth, button, paged);
            Position(_next, modeLeft - navWidth - gap, y, navWidth, button, paged);
            if (!empty || _expanded) y += button + gap;
            Position(_drop, 0, y, w, h - y - gap, empty && Adding || emptyCategory);
            var noMatch = _matches.Length == 0 && !Adding && _name.Text.Trim().Length > 0;
            Position(_emptySearch, 0, y, w, Px(92), noMatch);
            Position(_gallery, 0, y, w, rowHeight, !noMatch && !emptyCategory && (_matches.Length > 0 || home));
            UpdateGallery();
            y += rowHeight + Px(10);
            var partWidth = Math.Min(Px(150), w * 46 / 100);
            Position(_current, 0, y, w - partWidth - button - 2 * gap, button, ready);
            Position(_parts, w - partWidth - button - gap, y + Math.Max(0, button - _parts.PreferredHeight) / 2,
                partWidth, _parts.PreferredHeight, ready);
            Position(_menu, w - button, y, button, button, ready);
            y += button + Px(2);
            var stripHeight = Math.Clamp(h / 7, Px(compact ? 47 : 54), Px(77));
            var sliderY = h - stripHeight - button - Px(4);
            Position(_dial, 0, y, w, sliderY - y, ready);
            var label = Math.Min(w * 2 / 5, Px(81));
            Position(_summary, 0, sliderY, label, button, ready);
            Position(_slider, label, sliderY, w - label - gap - Px(54), button, ready);
            Position(_number, w - Px(54), sliderY, Px(54), button, ready);
            Position(_strip, 0, h - stripHeight, w, stripHeight, ready);
            var both = ready && _other.Visible;
            var split = both ? (w + gap) / 2 : 0;
            _other.SetBounds(0, Px(7), both ? split - gap : w, Px(36));
            _insert.SetBounds(split, Px(7), Math.Max(0, w - split), Px(36));
        }
        finally
        {
            _body.ResumeLayout(false);
            _arranging = false;
        }

        static void Position(Control control, int x, int y, int width, int height, bool show = true)
        {
            if (show) control.SetBounds(x, y, Math.Max(1, width), Math.Max(1, height));
            control.Visible = show;
        }
    }

    private void EnablePlacementDrag(Control control)
    {
        Point? start = null;
        control.MouseDown += (_, e) => start = e.Button == MouseButtons.Left &&
            (control != _strip || _strip.HitsFrame(e.Location)) ? e.Location : null;
        control.MouseUp += (_, _) => start = null;
        control.MouseMove += (_, e) =>
        {
            if (start is not { } origin || e.Button != MouseButtons.Left || Placement is null
                || Math.Abs(origin.X - e.X) + Math.Abs(origin.Y - e.Y) < SystemInformation.DragSize.Width) return;
            start = null;
            DragPlacement(control);
        };
    }

    private void DragPlacement(Control source)
    {
        if (Placement is not { } item) return;
        source.Capture = false;
        source.DoDragDrop(item, DragDropEffects.Copy);
    }

    private void SetDropHighlight(bool active)
    {
        if (_drop.Hot == active) return;
        _drop.Hot = active;
        _drop.Invalidate();
        _gallery.BackColor = active ? Theme.AccentSurface : Theme.Panel;
    }

    private sealed class DropTargetButton : Button
    {
        internal bool Intake, Hot;
        internal DropTargetButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            Font = Theme.UiFont(10f, FontStyle.Bold);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int S(int n) => LogicalToDeviceUnits(n);
            var accent = Theme.ReadableUiColor(Theme.Panel, Theme.Accent);
            var hover = Hot || Focused || ClientRectangle.Contains(PointToClient(MousePosition));
            using var bg = new SolidBrush(Theme.Mix(Theme.Panel, accent, hover ? .13f : .045f));
            using var pen = new Pen(hover ? accent : Theme.Mix(Theme.Panel, accent, .55f), S(1)) { DashPattern = [5, 4] };
            Theme.PaintUiSurface(g, bg, pen, ClientRectangle);
            var x = Width / 2;
            var y = Height / 2 - S(36);
            using var ring = new Pen(Color.FromArgb(70, accent), S(1));
            using var fill = new SolidBrush(Theme.AccentSurface);
            foreach (var offset in new[] { -30, 30, 0 })
            {
                var size = S(offset == 0 ? 72 : 54);
                var rect = new Rectangle(x + S(offset) - size / 2, y - size / 2, size, size);
                g.FillEllipse(fill, rect);
                g.DrawEllipse(ring, rect);
                rect.Inflate(-S(10), -S(10));
                SvgIcons.Draw(g, SvgIconKind.CharacterStudio, rect, offset == 0 ? Theme.AccentLabel : Theme.Muted);
            }
            var headline = Hot ? T("Release to recognize", "松开鼠标，识别角色")
                : Intake ? T("Drop symbols here", "将素材拖到这里") : "＋ " + AccessibleName;
            var help = Intake ? T("Select symbols or folders in Assets,\nthen drag them here.", "从素材库多选元件或文件夹\n也可以拖入舞台上的多个元件")
                : T("Choose symbols from the asset library.", "从素材库选取元件或文件夹");
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, headline, Font, new Rectangle(0, y + S(44), Width, S(26)), Theme.Text, flags);
            using var small = Theme.UiFont(8.5f);
            TextRenderer.DrawText(g, help, small, new Rectangle(S(4), y + S(72), Width - S(8), S(47)),
                Theme.PanelSecondaryText, flags | TextFormatFlags.WordBreak);
        }
    }
}
