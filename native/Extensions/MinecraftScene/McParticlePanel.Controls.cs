namespace VectorAnimationEngine;

// The dialog and the inspector use the same editors and draft. Editing only
// changes the preview. The host commits one settings record on confirmation.
internal sealed class McParticleControls : UserControl
{
    internal static bool Chinese => UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese;
    internal static string L(string english, string chinese) => Chinese ? chinese : english;

    internal static T Caption<T>(T control, string english, string chinese) where T : Control
    {
        UiLocalization.SetDataText(control, () => L(english, chinese));
        control.AccessibleName = control.Text;
        return control;
    }

    internal static Button Command(string english, string chinese, Action action)
    {
        var button = Caption(new Button { AutoEllipsis = true }, english, chinese);
        Theme.StyleStandardButton(button);
        button.Click += (_, _) => action();
        return button;
    }

    internal sealed class Segments : Panel
    {
        private readonly List<SegmentedButton> _buttons = [];

        internal Segments((string English, string Chinese)[] names, Action<int> select)
        {
            foreach (var (english, chinese) in names)
            {
                var index = _buttons.Count;
                var button = Caption(new SegmentedButton { CompactText = true, AutoEllipsis = true }, english, chinese);
                Theme.StyleSegmentedButton(button);
                button.Click += (_, _) => select(index);
                _buttons.Add(button);
                Controls.Add(button);
            }
        }

        internal void Mark(int selected)
        {
            for (var i = 0; i < _buttons.Count; i++)
                if (UiMotion.IsActive(_buttons[i]) != (selected == i))
                    Theme.StyleSegmentedButton(_buttons[i], selected == i);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            for (var i = 0; i < _buttons.Count; i++)
            {
                var x = i * Width / _buttons.Count;
                _buttons[i].SetBounds(x, 0, Math.Max(1, (i + 1) * Width / _buttons.Count - x - 1), Height);
            }
        }
    }

    private sealed record Row(Label? Label, Control Field, int Height, Func<bool>? Show);
    private sealed record Group(InspectorModuleStyle.Section Section, List<Row> Rows, Func<bool>? Show);
    private readonly List<Group> _groups = [];
    private readonly List<Action> _refresh = [];
    private readonly ThemedScrollPanel _scroll = new() { Dock = DockStyle.Fill, IsInspectorPage = true, ScrollOverClosedSelectors = true };
    private readonly McParticlePreview _preview = new();
    private readonly Label _summary = InspectorModuleStyle.CreateTextLabel();
    private readonly Button _color;
    private readonly bool _dialog;
    private readonly int _frame;
    private readonly int _count;
    private bool _changing;
    private bool _layingOut;
    private float _fps = 24;
    internal McParticleSettings Settings { get; private set; } = new();
    private bool IsBreak => Settings.Id == "block_break";

    internal McParticleControls(Control? gallery = null, int frame = 0, int count = 1, string? blockName = null)
    {
        _frame = frame;
        _count = count;
        _dialog = blockName is not null;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Panel;
        Controls.Add(_scroll);

        if (gallery is not null)
        {
            Section("Particle library", "粒子库");
            Full(gallery, 232);
        }
        if (_dialog)
        {
            Section("Break timing", "破坏时间");
            var target = InspectorModuleStyle.CreateTextLabel();
            UiLocalization.SetDataText(target, () => $"{blockName}  ·  {L($"Frame {frame}", $"当前第 {frame} 帧")}"
                + (count > 1 ? L($"  ·  {count} blocks", $"  ·  共 {count} 格") : ""));
            Full(target, 24);
            var delay = Number("Delay", "延迟", 0, 600, s => s.Delay, (s, v) => s with { Delay = (int)v }, frames: true);
            Quick(delay, [0, 1, 2, 3, 4], includeNow: true);
            if (count > 1)
                Number("Interval per block", "每格间隔", 0, 60, s => s.Stagger, (s, v) => s with { Stagger = (int)v }, frames: true);
        }
        else Section("Preview", "粒子预览");

        if (!_dialog) Full(_summary, 24);
        Full(_preview, _dialog ? (_count > 1 ? 96 : 120) : 120);
        if (!_dialog) Section("Basic settings", "基础设置");
        var duration = Number("Duration", "动画时长", 1, 600, s => s.Duration,
            (s, v) => s with { Duration = (int)v }, frames: true);
        if (_dialog)
        {
            var slider = new ModernSlider { Minimum = 1, Maximum = 600, OnInspectorSection = true, CompactWidth = true,
                AccessibleName = L("Duration in frames", "动画帧数") };
            slider.BindReadout(duration, 1);
            Full(slider, 24);
            Quick(duration, [6, 8, 12, 16, 24]);
            Full(_summary, 24);
        }
        else
        {
            Number("Delay", "延迟", 0, 600, s => s.Delay, (s, v) => s with { Delay = (int)v },
                frames: true, show: () => !IsBreak);
            Number("Offset X", "水平偏移", -1000, 1000, s => (decimal)s.OffsetX,
                (s, v) => s with { OffsetX = (float)v }, decimals: 1);
            Number("Offset Y", "垂直偏移", -1000, 1000, s => (decimal)s.OffsetY,
                (s, v) => s with { OffsetY = (float)v }, decimals: 1);
        }

        Section("Block break", "破坏效果", show: () => IsBreak);
        Toggle("Cracks before break", "破坏前裂纹", s => s.Cracks, (s, v) => s with { Cracks = v }, () => Settings.Delay > 0);
        Toggle("Drop item", "生成掉落物", s => s.Drop, (s, v) => s with { Drop = v });
        Section("Motion & physics", "运动与物理", expanded: !_dialog);
        Number("Fragments", "碎片数量", 1, 128, s => s.Count, (s, v) => s with { Count = (int)v }, show: () => IsBreak);
        Number("Emission rate", "发射率", .1m, 5, s => (decimal)s.Rate,
            (s, v) => s with { Rate = (float)v }, multiplier: true, show: () => !IsBreak);
        Number("Size", "尺寸", .1m, 5, s => (decimal)s.Size, (s, v) => s with { Size = (float)v }, multiplier: true);
        Number("Speed", "速度", 0, 5, s => (decimal)s.Speed, (s, v) => s with { Speed = (float)v }, multiplier: true);
        Number("Spread", "扩散范围", 0, 5, s => (decimal)s.Spread, (s, v) => s with { Spread = (float)v }, multiplier: true);
        Number("Gravity", "重力", 0, 5, s => (decimal)s.Gravity, (s, v) => s with { Gravity = (float)v }, multiplier: true);
        Toggle("Collision", "落地碰撞", s => s.Collision, (s, v) => s with { Collision = v });

        Section("Color & variation", "颜色与随机", expanded: false);
        _color = Command("Default", "默认", PickColor);
        Field("Tint", "着色", _color);
        Full(Command("Restore original colors", "恢复原色", () => Change(Settings with { TintArgb = null })));
        var seed = Number("Seed", "随机种子", 1, 999999, s => s.Seed, (s, v) => s with { Seed = (int)v });
        Full(Command("Randomize", "随机生成", () => seed.Value = Random.Shared.Next(1, 1000000)));
        _scroll.Content.SizeChanged += (_, _) => Arrange();
        UiLocalization.LanguageChanged += RefreshValues;
        RefreshValues();
    }

    internal void ExtraSection(string en, string zh, params Control[] children)
    {
        Section(en, zh, expanded: false);
        foreach (var child in children) Full(child);
        Arrange();
    }

    private void Section(string en, string zh, bool expanded = true, Func<bool>? show = null)
    {
        var section = new InspectorModuleStyle.Section(en, Arrange, expanded);
        Caption(section.Heading, en, zh);
        _groups.Add(new(section, [], show));
        _scroll.Content.Controls.Add(section);
    }

    private void Full(Control field, int height = Theme.ControlHeight)
    {
        var group = _groups[^1];
        group.Rows.Add(new(null, field, height, null));
        group.Section.Body.Controls.Add(field);
    }

    private void Field(string en, string zh, Control field, Func<bool>? show = null)
    {
        var group = _groups[^1];
        var label = Caption(InspectorModuleStyle.CreateFieldLabel(en), en, zh);
        label.Dock = DockStyle.None;
        group.Rows.Add(new(label, field, Theme.ControlHeight, show));
        group.Section.Body.Controls.AddRange([label, field]);
        _refresh.Add(() => field.AccessibleName = L(en, zh));
    }

    private ModernNumericUpDown Number(string en, string zh, decimal min, decimal max,
        Func<McParticleSettings, decimal> read, Func<McParticleSettings, decimal, McParticleSettings> write,
        bool multiplier = false, bool frames = false, Func<bool>? show = null, int decimals = 0)
    {
        if (multiplier) decimals = 1;
        var field = new ModernNumericUpDown
        {
            MouseWheelChangesValue = false, Minimum = min, Maximum = max, DecimalPlaces = decimals,
            Increment = decimals > 0 ? .1m : 1, ShowSuffix = multiplier || frames
        };
        InspectorModuleStyle.StyleField(field);
        field.Font = Theme.UiFont(11f);
        field.ValueChanged += (_, _) => { if (!_changing) Change(write(Settings, field.Value)); };
        _refresh.Add(() =>
        {
            field.Suffix = frames ? L("fr", "帧") : multiplier ? "×" : "";
            var value = Math.Clamp(read(Settings), min, max);
            if (value != field.Value) field.Value = value;
        });
        Field(en, zh, field, show);
        return field;
    }

    private void Quick(ModernNumericUpDown field, int[] values, bool includeNow = false)
    {
        var names = values.Select(v => includeNow
            ? v == 0 ? ("Now", "此帧") : ($"+{v}", $"+{v} 帧")
            : (v.ToString(), v.ToString())).ToArray();
        var segments = new Segments(names, i => field.Value = values[i]);
        _refresh.Add(() => segments.Mark(Array.IndexOf(values, (int)field.Value)));
        Full(segments, 28);
    }

    private void Toggle(string en, string zh, Func<McParticleSettings, bool> read,
        Func<McParticleSettings, bool, McParticleSettings> write, Func<bool>? available = null)
    {
        var field = new ModernToggleSwitch { AutoSize = false };
        field.CheckedChanged += (_, _) => { if (!_changing) Change(write(Settings, field.Checked)); };
        _refresh.Add(() =>
        {
            field.Enabled = available?.Invoke() ?? true;
            field.Checked = read(Settings) && field.Enabled;
        });
        Field(en, zh, field);
    }

    private void PickColor()
    {
        using var picker = new ProfessionalColorPickerDialog(Color.FromArgb(Settings.TintArgb ?? Color.White.ToArgb()),
            L("Particle tint", "粒子着色"));
        if (picker.ShowDialog(this) == DialogResult.OK) Change(Settings with { TintArgb = picker.Color.ToArgb() });
    }

    internal void LoadDraft(McParticleSettings settings, Bitmap? source, float fps)
    {
        _fps = fps;
        _preview.SetSource(source);
        Change(settings, force: true);
    }

    private void Change(McParticleSettings settings, bool force = false)
    {
        if (_changing || !force && Settings == settings) return;
        var changedType = Settings.Id != settings.Id;
        Settings = settings;
        RefreshValues();
        _preview.Render(settings, _fps);
        if (force || changedType) Arrange();
    }

    private void RefreshValues()
    {
        _changing = true;
        try
        {
            foreach (var update in _refresh) update();
            _preview.AccessibleName = L("Particle preview", "粒子预览");
            UiLocalization.SetDataText(_color, Settings.TintArgb is { } argb
                ? $"#{argb & 0xFFFFFF:X6}" : L("Default", "默认"));
            if (_dialog)
            {
                var first = (long)_frame + Settings.Delay;
                var last = first + (_count - 1) * Settings.Stagger;
                var end = last + Settings.Duration - 1;
                var range = first == last ? first.ToString() : $"{first}–{last}";
                UiLocalization.SetDataText(_summary, L($"Break at {range}  ·  Ends at {end}", $"第 {range} 帧破坏  ·  第 {end} 帧播放结束"));
            }
            else
            {
                var item = McParticleCatalog.Items.FirstOrDefault(x => x.Id == Settings.Id);
                var mode = item.Mode switch
                {
                    "burst" => L("Burst", "爆发"),
                    "rain" => L("Rain", "降落"),
                    "fountain" => L("Fountain", "喷泉"),
                    "preset" => L("Preset", "组合预设"),
                    _ => L("Stream", "持续")
                };
                UiLocalization.SetDataText(_summary, $"{McParticleGallery.DisplayLabel(Settings.Id, item.Label ?? Settings.Id)}  ·  {mode}");
            }
        }
        finally { _changing = false; }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Arrange();
    }

    private void Arrange()
    {
        if (_layingOut || IsDisposed || _scroll is null || _groups is null) return;
        _layingOut = true;
        _scroll.SuspendContentLayout();
        try
        {
            var width = Math.Max(1, _scroll.ContentViewportWidth - _scroll.ContentPadding.Horizontal);
            var inner = Math.Max(1, width - LogicalToDeviceUnits(InspectorModuleStyle.SectionInset) * 2);
            var gap = LogicalToDeviceUnits(8);
            var split = (int)(inner * .48f);
            var top = 0;
            foreach (var (section, rows, show) in _groups)
            {
                var visible = show?.Invoke() ?? true;
                section.Visible = visible;
                if (!visible) continue;
                var y = 0;
                foreach (var row in rows)
                {
                    var display = row.Show?.Invoke() ?? true;
                    row.Field.Visible = display;
                    if (row.Label is not null) row.Label.Visible = display;
                    if (!display) continue;
                    var height = LogicalToDeviceUnits(row.Height);
                    row.Label?.SetBounds(0, y, Math.Max(1, split - gap), height);
                    var x = row.Label is null ? 0 : split;
                    row.Field.SetBounds(x, y, Math.Max(1, inner - x), height);
                    y += height + gap;
                }
                top = section.Arrange(top, width, y);
            }
        }
        finally
        {
            try { _scroll.ResumeContentLayout(true); }
            finally { _layingOut = false; }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) UiLocalization.LanguageChanged -= RefreshValues;
        base.Dispose(disposing);
    }
}
