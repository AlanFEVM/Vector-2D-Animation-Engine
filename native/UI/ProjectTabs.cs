namespace VectorAnimationEngine;

internal readonly record struct ProjectTabCaption(string Name, string Path, bool Dirty)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) || Name == "Untitled Project"
        ? UiLocalization.T("Untitled Project") : Name;
    public string Text => DisplayName + (Dirty ? " *" : "");
}

internal sealed class ProjectTabs : Panel
{
    private const int TopGap = 3;
    internal const int LogicalHeight = 36;
    private const int MinimumTabWidth = 128;
    private const int MaximumTabWidth = 224;
    private const int CloseWidth = 27;
    private const int LeadingInset = 8;
    private const int ActionWidth = 28;
    private const int TabGap = 4;
    private const int DirtyMarkerWidth = 12;
    private const int IconSize = 16;
    private const int CaptionInset = 10 + IconSize + 6;
    private Color StripSurface => SystemInformation.HighContrast
        ? SystemColors.Control : Theme.App;

    private readonly ToolTip _toolTip = new();
    private readonly AnimatedContextMenuStrip _overflowMenu = new();
    private readonly TabButton _add = new(SvgIconKind.Add);
    private readonly TabButton _overflow = new(SvgIconKind.ChevronDown);
    private readonly List<ProjectTab> _tabs = [];
    private ProjectTabCaption[] _captions = [];
    private int _activeIndex;

    public ProjectTabs()
    {
        BackColor = StripSurface;
        Height = LogicalHeight;
        SetStyle(ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.PageTabList;
        TabStop = false;
        Theme.StyleToolTip(_toolTip);
        _add.Click += (_, _) => NewProjectRequested?.Invoke();
        _overflow.Click += (_, _) => ShowOverflow();
        Controls.Add(_add);
        Controls.Add(_overflow);
        UiLocalization.LanguageChanged += RefreshCaptions;
        RefreshCaptions();
    }

    public event Action? RenameRequested;
    public event Action? NewProjectRequested;
    public event Action<int>? TabSelected;
    public event Action<int>? TabClosed;

    internal Rectangle ActiveCaptionBounds
    {
        get
        {
            var tab = _tabs[_activeIndex];
            var bounds = tab.Caption.Bounds;
            var inset = Scale(CaptionInset);
            bounds.X += inset;
            bounds.Width = Math.Max(0, bounds.Width - inset);
            bounds.Offset(Left + tab.Left, Top + tab.Top);
            return bounds;
        }
    }

    public void SetTabs(ProjectTabCaption[] captions, int activeIndex)
    {
        if (_activeIndex == activeIndex && _captions.AsSpan().SequenceEqual(captions)) return;
        var previous = _captions;
        _activeIndex = activeIndex;
        _captions = captions;
        if (_tabs.Count == captions.Length)
        {
            UpdateCaptions(previous);
            return;
        }

        SuspendLayout();
        try
        {
            while (_tabs.Count > captions.Length)
            {
                var tab = _tabs[^1];
                _toolTip.SetToolTip(tab.Caption, null);
                _toolTip.SetToolTip(tab.Close, null);
                tab.Dispose();
                _tabs.RemoveAt(_tabs.Count - 1);
            }
            while (_tabs.Count < captions.Length) AddTab(_tabs.Count);
            UpdateCaptions(previous);
        }
        finally { ResumeLayout(performLayout: true); }
    }

    private void AddTab(int index)
    {
        // Let LayoutTabs create handles only for tabs that fit in the strip.
        var tab = new ProjectTab { TabIndex = index, Visible = false };
        tab.Caption.Click += (_, _) =>
        {
            if (tab.Selected) RenameRequested?.Invoke();
            else TabSelected?.Invoke(index);
        };
        tab.Close.Click += (_, _) => TabClosed?.Invoke(index);
        void CloseWithMiddleButton(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Middle && sender is Control control
                && control.ClientRectangle.Contains(e.Location))
                TabClosed?.Invoke(index);
        }
        tab.Caption.MouseUp += CloseWithMiddleButton;
        tab.Close.MouseUp += CloseWithMiddleButton;
        _tabs.Add(tab);
        Controls.Add(tab);
    }

    private void RefreshCaptions() => UpdateCaptions(previous: null);

    private void UpdateCaptions(ProjectTabCaption[]? previous)
    {
        // Language changes replace all localized labels. Ordinary selection and
        // dirty-state changes leave unrelated native tooltips and captions intact.
        if (previous is null)
        {
            AccessibleName = UiLocalization.T("Project tabs");
            _add.AccessibleName = UiLocalization.T("New Project");
            _overflow.AccessibleName = AccessibleName;
            _toolTip.SetToolTip(_add, _add.AccessibleName);
            _toolTip.SetToolTip(_overflow, _overflow.AccessibleName);
        }
        var layout = previous is null || previous.Length != _tabs.Count;
        for (var index = 0; index < _tabs.Count; index++)
        {
            var tab = _tabs[index];
            var caption = _captions[index];
            var selected = index == _activeIndex;
            var changed = previous is null || index >= previous.Length || previous[index] != caption;
            if (!changed && tab.Selected == selected) continue;

            layout |= tab.Selected != selected;
            tab.Selected = selected;
            if (changed)
            {
                if (previous is null || index >= previous.Length || previous[index].Name != caption.Name)
                {
                    layout = true;
                    UiLocalization.SetDataText(tab.Caption, caption.DisplayName);
                    tab.Close.AccessibleName = string.Format(UiLocalization.T("Close project {0}"), caption.DisplayName);
                    _toolTip.SetToolTip(tab.Close, tab.Close.AccessibleName);
                }
                tab.Caption.Dirty = caption.Dirty;
                tab.Caption.AccessibleName = caption.Text;
                tab.Caption.AccessibleDescription = caption.Path;
            }
            var tip = string.IsNullOrEmpty(caption.Path) ? caption.Text : caption.Path;
            if (tab.Selected) tip += Environment.NewLine + UiLocalization.T("Click to rename project");
            _toolTip.SetToolTip(tab.Caption, tip);
            tab.Invalidate(true);
        }
        // The dirty marker has dedicated space even when hidden.
        if (!layout) return;
        _add.TabIndex = _tabs.Count;
        _overflow.TabIndex = _add.TabIndex + 1;
        LayoutTabs();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        LayoutTabs();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutTabs();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(StripSurface);
        using var border = new Pen(SystemInformation.HighContrast ? SystemColors.ControlText : Theme.Border);
        if (SystemInformation.HighContrast)
            e.Graphics.DrawLine(border, 0, Height - 1, Width, Height - 1);
        var inset = Scale(10);
        foreach (var tab in _tabs)
        {
            if (!tab.Visible || tab.Selected || tab.Left <= Scale(LeadingInset) || tab.TabIndex == _activeIndex + 1) continue;
            var x = tab.Left - Scale(TabGap) / 2;
            e.Graphics.DrawLine(border, x, inset, x, Height - inset);
        }
    }

    private int Scale(int logical) => (int)Math.Round(logical * DeviceDpi / 96d);

    private void LayoutTabs()
    {
        var actionWidth = Math.Min(Scale(ActionWidth), Width);
        var top = Scale(TopGap);
        var itemHeight = Math.Max(0, Height - top);
        var gap = Scale(TabGap);
        var minimumTab = Scale(MinimumTabWidth) + gap;
        var x = Math.Min(Scale(LeadingInset), Math.Max(0, Width - actionWidth * 2));
        var room = Math.Max(0, Width - x - actionWidth);
        var showOverflow = _tabs.Count > 1 && _tabs.Count * minimumTab > room && room >= actionWidth;
        if (showOverflow) room -= actionWidth;
        var count = Math.Min(_tabs.Count, Math.Max(1, room / minimumTab));
        if (room < Scale(CloseWidth + CaptionInset + 28)) count = 0;
        if (count == 0 && _tabs.Count > 0) showOverflow = room >= actionWidth;
        var first = Math.Clamp(_activeIndex - count + 1, 0, _tabs.Count - count);
        var availableTabWidth = Math.Max(0, room - count * gap);
        var preferred = 0;
        for (var index = first; index < first + count; index++)
            preferred += _tabs[index].PreferredWidth;
        var compressed = preferred > availableTabWidth;
        SuspendLayout();
        try
        {
            for (var index = 0; index < _tabs.Count; index++)
            {
                var tab = _tabs[index];
                if (index < first || index >= first + count)
                {
                    tab.Visible = false;
                    continue;
                }
                var width = compressed ? availableTabWidth / count : tab.PreferredWidth;
                tab.SetBounds(x, top, width, itemHeight);
                tab.Visible = true;
                x += width + gap;
            }
            _add.SetBounds(x, top, actionWidth, itemHeight);
            _overflow.Visible = showOverflow;
            _overflow.SetBounds(_add.Right, top, actionWidth, itemHeight);
        }
        finally { ResumeLayout(performLayout: true); }
        Invalidate();
    }

    private void ShowOverflow()
    {
        while (_overflowMenu.Items.Count > 0) _overflowMenu.Items[0].Dispose();
        for (var index = 0; index < _captions.Length; index++)
        {
            var tabIndex = index;
            var item = new ToolStripMenuItem { Checked = index == _activeIndex };
            UiLocalization.SetDataText(item, _captions[index].Text.Replace("&", "&&"));
            item.Click += (_, _) => TabSelected?.Invoke(tabIndex);
            _overflowMenu.Items.Add(item);
        }
        _overflowMenu.Show(_overflow, new Point(0, _overflow.Height));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiLocalization.LanguageChanged -= RefreshCaptions;
            _overflowMenu.Dispose();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ProjectTab : Panel
    {
        private int _measuredDpi = -1;
        private int _preferredWidth;
        public TabButton Caption { get; } = new() { AccessibleRole = AccessibleRole.PageTab, TabIndex = 0 };
        public TabButton Close { get; } = new(SvgIconKind.Close) { TabIndex = 1 };
        public bool Selected { get; set; }
        public int PreferredWidth
        {
            get
            {
                if (_measuredDpi == DeviceDpi) return _preferredWidth;
                var scale = DeviceDpi / 96d;
                var textWidth = TextRenderer.MeasureText(Caption.Text, Caption.Font).Width;
                var padding = (int)Math.Round((CloseWidth + CaptionInset + 7 + DirtyMarkerWidth) * scale);
                _preferredWidth = Math.Clamp(textWidth + padding,
                    (int)Math.Round(MinimumTabWidth * scale), (int)Math.Round(MaximumTabWidth * scale));
                _measuredDpi = DeviceDpi;
                return _preferredWidth;
            }
        }

        public ProjectTab()
        {
            TabStop = false;
            Caption.TextChanged += (_, _) => _measuredDpi = -1;
            Caption.FontChanged += (_, _) => _measuredDpi = -1;
            Controls.Add(Caption);
            Controls.Add(Close);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var closeWidth = Math.Min(Width, (int)Math.Round(CloseWidth * DeviceDpi / 96d));
            Caption.SetBounds(0, 0, Width - closeWidth, Height);
            Close.SetBounds(Caption.Right, 0, closeWidth, Caption.Height);
        }
    }

    private sealed class TabButton : Button
    {
        private const TextFormatFlags CaptionFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        private readonly SvgIconKind? _icon;
        private bool _hovered;
        private bool _pressed;
        public bool Dirty { get; set; }

        public TabButton(SvgIconKind? icon = null)
        {
            _icon = icon;
            Font = Theme.UiFont(9.5f, FontStyle.Bold);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseMnemonic = false;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            MouseEnter += (_, _) => SetPointerState(hovered: true, pressed: _pressed);
            MouseLeave += (_, _) => SetPointerState(hovered: false, pressed: false);
            MouseDown += (_, e) => SetPointerState(_hovered, e.Button == MouseButtons.Left);
            MouseUp += (_, _) => SetPointerState(_hovered, pressed: false);
            MouseCaptureChanged += (_, _) => { if (!Capture) SetPointerState(_hovered, pressed: false); };
        }

        private void SetPointerState(bool hovered, bool pressed)
        {
            if (_hovered == hovered && _pressed == pressed) return;
            _hovered = hovered;
            _pressed = pressed;
            if (Parent is ProjectTab tab) tab.Invalidate(true);
            else Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new TabAccessibleObject(this);

        private sealed class TabAccessibleObject(TabButton owner) : ControlAccessibleObject(owner)
        {
            public override AccessibleStates State => owner.AccessibleRole == AccessibleRole.PageTab
                && owner.Parent is ProjectTab { Selected: true } ? base.State | AccessibleStates.Selected : base.State;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var tab = Parent as ProjectTab;
            var selected = tab?.Selected == true;
            var hovered = Enabled && (tab is null ? _hovered : tab.Caption._hovered || tab.Close._hovered);
            var highContrast = SystemInformation.HighContrast;
            var stripSurface = ((tab?.Parent ?? Parent) as ProjectTabs)?.StripSurface ?? Theme.Top;
            var surface = highContrast && (selected || hovered) ? SystemColors.Highlight
                : selected ? Theme.Top
                : hovered ? Theme.Mix(stripSurface, Theme.Text, _pressed ? 0.10f : 0.06f) : stripSurface;
            e.Graphics.Clear(stripSurface);
            if (tab is not null && (selected || hovered))
            {
                // Both child buttons paint the same tab outline, clipped to their own bounds.
                using var fill = new SolidBrush(surface);
                Theme.FillUiRectangle(e.Graphics, fill, new Rectangle(-Left, 0, tab.Width, Height + Scale(8)));
            }
            else if (highContrast && hovered) e.Graphics.Clear(surface);

            var foreground = highContrast
                ? !Enabled ? SystemColors.GrayText : selected || hovered ? SystemColors.HighlightText : SystemColors.ControlText
                : !Enabled ? Theme.DisabledText : hovered ? Theme.Text : selected && _icon is null ? Theme.Accent : Theme.SecondaryText;
            if (_icon is { } icon)
            {
                var size = Math.Min(Math.Min(Width, Height), Scale(icon == SvgIconKind.Close ? 16 : 20));
                var bounds = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
                if (_hovered && Enabled && tab is not null)
                {
                    using var fill = new SolidBrush(highContrast ? surface : Theme.Mix(surface, foreground, _pressed ? 0.18f : 0.1f));
                    Theme.FillUiRectangle(e.Graphics, fill, Rectangle.Inflate(bounds, Scale(3), Scale(3)));
                }
                SvgIcons.Draw(e.Graphics, icon, bounds, Theme.ReadableUiColor(surface, foreground));
            }
            else
            {
                var size = Scale(IconSize);
                var iconBounds = new Rectangle(Scale(10), (Height - size) / 2, size, size);
                SvgIcons.Draw(e.Graphics, selected ? SvgIconKind.FilledFolder : SvgIconKind.Folder,
                    iconBounds, Theme.ReadableUiColor(surface, foreground));
                var inset = Scale(CaptionInset);
                var markerWidth = Scale(DirtyMarkerWidth);
                var bounds = new Rectangle(inset, 0, Math.Max(0, Width - inset - markerWidth - Scale(2)), Height);
                var textColor = Theme.ReadableText(surface, foreground);
                TextRenderer.DrawText(e.Graphics, Text, Font, bounds, textColor, CaptionFlags);
                if (Dirty)
                {
                    var markerFlags = CaptionFlags & ~TextFormatFlags.EndEllipsis;
                    var textWidth = TextRenderer.MeasureText(e.Graphics, Text, Font, Size.Empty, markerFlags).Width;
                    var marker = new Rectangle(bounds.Left + Math.Min(textWidth, bounds.Width) + Scale(3),
                        0, markerWidth, Height);
                    TextRenderer.DrawText(e.Graphics, "*", Font, marker, textColor, markerFlags);
                }
            }
            if (Focused && ShowFocusCues)
                Theme.DrawKeyboardFocus(e.Graphics, Rectangle.Inflate(ClientRectangle, -Scale(3), -Scale(3)), foreground, surface);
        }

        private int Scale(int logical) => (int)Math.Round(logical * DeviceDpi / 96d);
    }
}
