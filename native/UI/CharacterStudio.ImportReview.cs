namespace VectorAnimationEngine;

internal sealed partial class CharacterStudio
{
    private sealed class ImportReview : ModernDialogForm
    {
        private readonly CharacterIntake _intake;
        private readonly VectorProject _source;
        private readonly Dictionary<string, DrawingObjectDefinition> _symbols;
        private readonly ThemedScrollPanel _inspector = new() { ScrollOverClosedSelectors = true };
        private readonly List<(InspectorModuleStyle.Section Section, Control[] Rows)> _sections = [];
        private readonly ToolTip _tips = new();
        private readonly CharacterDirectionDial _dial = new();
        private readonly Label _title = PluginUi.Caption("");
        private readonly Label _sourceLabel = PluginUi.Caption("");
        private readonly Label _count = PluginUi.Caption("");
        private Bitmap? _artwork;
        private int _anchor, _focus;
        private readonly ModernTextInput _asset = Field(T("Asset name", "素材名"));
        private readonly ModernTextInput _part = Field(T("Part", "部件"));
        private readonly ComboBox _scope = Selector(T("Import as", "导入方式"));
        private readonly CharacterProfile? _append;
        private string _characterName;
        private bool SingleCharacter => _scope.SelectedIndex == 0;
        internal string FocusedPart => Current.Part.Trim();
        private readonly ModernTextInput _frameName = Field(T("Frame name", "帧名"));
        private readonly ModernTextInput _prefix = Field(T("Base name", "统一名称"));
        private readonly ModernTextInput _suffix = Field(T("Suffix", "后缀"));
        private readonly ComboBox _naming = Selector(T("Batch naming", "统一命名"));
        private readonly ModernNumericUpDown _from = Endpoint(-90, T("From (°)", "起始角度"));
        private readonly ModernNumericUpDown _to = Endpoint(90, T("To (°)", "结束角度"));
        private readonly Label _batch = PluginUi.Caption("");
        private readonly Button _applyAngles, _applyNames;
        private Control? _kindRow;
        private readonly ComboBox _kind = Selector(T("Category", "分类"));
        private readonly ComboBox _layer = Selector(T("Layers, front first", "图层，从前到后"));
        private readonly ComboBox _layout = Selector(T("Direction order", "角度排列"));
        private readonly ModernNumericUpDown _angle = new() { Minimum = -180, Maximum = 180, MouseWheelChangesValue = false };
        private readonly ModernNumericUpDown _x = Shift("X"), _y = Shift("Y");
        private readonly ModernToggleSwitch _directed = new() { AutoSize = false };
        private readonly CharacterFrameStrip _strip;
        private readonly Label _hint = PluginUi.Caption("");
        private readonly Button _stack, _split, _up, _down, _front, _back, _remove;
        private readonly Dictionary<CharacterIntake.Pose, Bitmap?> _thumbs = [];
        private int[] _selection = [];
        private int[] _sequence = [];
        private bool _binding = true, _pendingAngles, _pendingNames;
        private List<CharacterIntake.Pose> Rows => _intake.Rows;
        private CharacterIntake.Pose Current => Rows[_focus];
        internal CharacterProfile[] Result { get; private set; } = [];

        internal ImportReview(VectorProject source, CharacterIntake intake, int first,
            CharacterProfile? append, bool single, bool editing)
            : base(append != null ? T($"Add parts · {append.Name}", $"添加部件 · {append.Name}")
                : T("Review parts and frames", "确认导入 · 部件与帧"), new Size(1040, 750))
        {
            MinimumSize = new Size(880, 630);
            _intake = intake;
            _source = source;
            _append = append;
            _characterName = append?.Name ?? Rows[first].Name;
            _asset.ReadOnly = append != null;
            _scope.Items.AddRange([T("One character", "同一角色"), T("By asset", "按素材分组")]);
            _scope.SelectedIndex = single ? 0 : 1;
            _scope.Enabled = !editing && append == null;
            _applyAngles = ApplyButton(T("Apply angles", "应用角度"), Arrange);
            _applyNames = ApplyButton(T("Apply frame names", "应用帧名"), ApplyNames);
            _naming.Items.AddRange([T("Name + 01, 02…", "名称 + 序号"), T("Name + angle", "名称 + 角度"),
                T("Angle only", "仅角度")]);
            _naming.SelectedIndex = 0;
            _prefix.PlaceholderText = T("Base name", "统一名称");
            _suffix.PlaceholderText = T("Suffix", "后缀（可选）");
            _symbols = source.DrawingObjects.ToDictionary(s => s.Id);
            _strip = new CharacterFrameStrip
            {
                Font = Theme.UiFont(8.5f),
                Review = new(i => Array.BinarySearch(_selection, i) >= 0,
                    i => (Rows[i].Part, Rows[i].Layers.Length), PickPose, SelectAllPoses)
            };
            _stack = Command(SvgIconKind.Objects, T("Stack", "叠为一帧"), () =>
            {
                _intake.Stack(_selection);
                SelectRow(_selection[0]);
            });
            _split = Command(SvgIconKind.SplitClip, T("Split", "拆层"), () =>
            {
                _intake.Split(_selection[0]);
                SelectRow(_selection[0]);
            });
            _up = Command(SvgIconKind.ChevronLeft, T("Move frame left", "帧左移"), () => MovePose(-1), true);
            _down = Command(SvgIconKind.ChevronRight, T("Move frame right", "帧右移"), () => MovePose(1), true);
            _remove = Command(SvgIconKind.AudioDelete, T("Remove from import", "从本次导入移除"), () =>
            {
                foreach (var i in _selection.Reverse()) Rows.RemoveAt(i);
                SelectRow(Math.Min(_selection[0], Rows.Count - 1));
            }, true);
            _front = Command(SvgIconKind.ChevronUp, T("Move layer forward", "图层前移"), () => MoveLayer(-1), true);
            _back = Command(SvgIconKind.ChevronDown, T("Move layer back", "图层后移"), () => MoveLayer(1), true);
            _layout.Items.AddRange([T("Custom range", "自定义范围"), T("Left → Right", "左 → 正 → 右"),
                T("Full turn", "正面起，转一圈"), T("Reverse angles", "反转角度"),
                T("No angles", "普通帧序列")]);
            _tips.SetToolTip(_layout, T("Set the order, then click Apply", "按当前帧顺序分配角度，点应用后生效"));
            _layout.SelectedIndex = 0;
            foreach (var kind in Enum.GetValues<CharacterAssetKind>()) _kind.Items.Add(CategoryName(kind));
            BuildReview();
            CancelButton = AddDialogAction(T("Cancel", "取消"), DialogResult.Cancel);
            AcceptButton = AddDialogAction(T("Confirm", "确认导入"), DialogResult.OK, DialogActionStyle.Primary, Confirm);
            _dial.Picked += i => SelectRow(_sequence[i]);
            _scope.SelectedIndexChanged += (_, _) => { BindSelection(); ArrangeInspector(); };
            _asset.TextChanged += (_, _) =>
            {
                if (_binding || _append != null) return;
                if (SingleCharacter) { _characterName = _asset.Text; RefreshStrip(); }
                else Edit(p => p.Name = _asset.Text);
            };
            _frameName.TextChanged += (_, _) =>
            {
                if (_selection.Length == 1) Edit(p => p.CustomLabel = _frameName.Text);
            };
            _layout.SelectedIndexChanged += (_, _) =>
            {
                _from.Enabled = _to.Enabled = _layout.SelectedIndex == 0;
                _pendingAngles = true;
            };
            _naming.SelectedIndexChanged += (_, _) =>
            {
                _prefix.Enabled = _suffix.Enabled = _naming.SelectedIndex != 2;
                _pendingNames = true;
            };
            _part.TextChanged += (_, _) => Edit(p => p.Part = _part.Text);
            _kind.SelectedIndexChanged += (_, _) => Edit(p => p.Kind = (CharacterAssetKind)_kind.SelectedIndex);
            _directed.CheckedChanged += (_, _) =>
            {
                if (_binding) return;
                _angle.Enabled = _directed.Checked;
                EditAngle();
            };
            _angle.ValueChanged += (_, _) => EditAngle();
            _from.ValueChanged += (_, _) => _pendingAngles = true;
            _to.ValueChanged += (_, _) => _pendingAngles = true;
            _prefix.TextChanged += (_, _) => _pendingNames = true;
            _suffix.TextChanged += (_, _) => _pendingNames = true;
            _layer.SelectedIndexChanged += (_, _) => { if (!_binding) BindLayer(); };
            _x.ValueChanged += (_, _) => ShiftLayer();
            _y.ValueChanged += (_, _) => ShiftLayer();
            Shown += (_, _) => SelectRow(first);
        }

        private static ModernTextInput Field(string name) => new()
        {
            AccessibleName = name, MaxLength = DrawingObjectSymbolPackage.MaxSymbolNameLength,
            PlaceholderText = T("Mixed", "多种值")
        };

        private static ModernNumericUpDown Endpoint(int value, string title) => new()
        {
            Minimum = -360, Maximum = 360, Value = value, AccessibleName = title, MouseWheelChangesValue = false
        };

        private static ModernNumericUpDown Shift(string axis) => new()
        {
            AccessibleName = T("Layer offset ", "图层偏移 ") + axis, Minimum = -5000000, Maximum = 5000000,
            DecimalPlaces = 2, MouseWheelChangesValue = false
        };

        private void BuildReview()
        {
            _title.Font = Theme.UiFont(10.5f, FontStyle.Bold);
            _sourceLabel.ForeColor = _hint.ForeColor = Theme.SecondaryText;
            _sourceLabel.Font = _hint.Font = Theme.UiFont(8.5f);
            _count.TextAlign = ContentAlignment.MiddleRight;
            _count.ForeColor = Theme.AccentLabel;
            var header = _scope.Enabled ? Line((_scope, 172), (_title, 0), (_count, 148))
                : Line((_title, 0), (_count, 148));
            var assign = PartMenu();
            var selectPart = Command(SvgIconKind.Select, T("Same part", "选同类"), () =>
            {
                _selection = _sequence;
                _anchor = _focus;
                BindSelection();
            });
            _batch.ForeColor = Theme.AccentLabel;
            _batch.Font = Theme.UiFont(8.5f);
            var grouping = Line((_batch, 0), (selectPart, 154), (assign, 144));
            var canvas = new ReviewCanvas();
            _dial.Dock = DockStyle.Fill;
            canvas.Controls.Add(_dial);
            var all = Command(SvgIconKind.Select, T("All", "全选"), SelectAllPoses);
            var toolbar = Line((all, 98), (_stack, 138), (_split, 106), (new Panel(), 0),
                (_up, 38), (_down, 38), (_remove, 38));
            var left = new TableLayoutPanel { ColumnCount = 1, RowCount = 7, Margin = Padding.Empty };
            left.ColumnStyles.Add(new(SizeType.Percent, 100));
            foreach (var (control, h) in new (Control, int)[] { (header, 38), (canvas, 0),
                (_sourceLabel, 30), (grouping, 40), (toolbar, 40), (_strip, 124), (_hint, 30) })
            {
                left.RowStyles.Add(h == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, h));
                control.Dock = DockStyle.Fill;
                control.Margin = control == toolbar || control == grouping ? new Padding(0, 4, 0, 4)
                    : control == header ? new Padding(0, 0, 0, 6) : Padding.Empty;
                left.Controls.Add(control);
            }
            var body = Line((left, 0), (_inspector, 350));
            _inspector.Margin = new Padding(16, 0, 0, 0);
            body.Dock = DockStyle.Fill;
            DialogContent.Controls.Add(body);

            _kindRow = FieldRow(T("Asset type", "素材类型"), _kind);
            AddSection(T("Parts", "部件分类"), true,
                FieldRow(T("Name", "角色 / 素材名"), _asset),
                _kindRow, FieldRow(T("Part", "当前分类"), _part));
            _directed.Text = T("Angle (°)", "单帧角度 (°)");
            _directed.AccessibleName = T("Use angle", "指定角度");
            foreach (var field in new Control[] { _layout, _naming, _from, _to, _prefix, _suffix })
                InspectorModuleStyle.StyleField(field);
            AddSection(T("Direction", "角度排列"), true,
                FieldRow(_directed.Text, _angle, captionControl: _directed),
                Line((_layout, 0), (_applyAngles, 104)),
                Line((_from, 0), (PluginUi.Caption(T("to", "至")), 34), (_to, 136)));
            AddSection(T("Frame names", "帧命名"), true,
                FieldRow(T("This frame", "单帧名称"), _frameName),
                Line((_naming, 0), (_applyNames, 104)),
                Line((_prefix, 0), (_suffix, 144)));
            AddSection(T("Layers · front first", "图层 · 从前到后"), false,
                Line((_layer, 0), (_front, 38), (_back, 38)),
                FieldRow(T("Offset X", "水平偏移 X"), _x), FieldRow(T("Offset Y", "垂直偏移 Y"), _y));
            _inspector.SizeChanged += (_, _) => ArrangeInspector();
            DpiChanged += (_, _) => ArrangeInspector();
            ArrangeInspector();
        }

        private static TableLayoutPanel FieldRow(string label, Control field, Button? extra = null, Control? captionControl = null)
        {
            field.AccessibleName = label;
            InspectorModuleStyle.StyleField(field);
            var row = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            row.ColumnStyles.Add(new(SizeType.Percent, 48));
            row.ColumnStyles.Add(new(SizeType.Percent, 52));
            row.RowStyles.Add(new(SizeType.Percent, 100));
            var caption = captionControl ?? InspectorModuleStyle.CreateFieldLabel(label);
            caption.Dock = DockStyle.Fill;
            caption.Margin = Padding.Empty;
            row.Controls.Add(caption);
            Control input = extra == null ? field : Line((field, 0), (extra, 38));
            input.Margin = Padding.Empty;
            input.Dock = DockStyle.Fill;
            row.Controls.Add(input);
            return row;
        }

        private void AddSection(string title, bool expanded, params Control[] rows)
        {
            var section = new InspectorModuleStyle.Section(title, ArrangeInspector, expanded);
            foreach (var row in rows) row.BackColor = InspectorModuleStyle.SectionSurface;
            section.Body.Controls.AddRange(rows);
            _sections.Add((section, rows));
            _inspector.Content.Controls.Add(section);
        }

        private void ArrangeInspector()
        {
            var top = 0;
            var width = _inspector.ContentViewportWidth;
            if (width <= 0) return;
            _inspector.SuspendContentLayout();
            try
            {
                foreach (var (section, rows) in _sections)
                {
                    var hideKind = SingleCharacter && rows.Contains(_kindRow);
                    if (_kindRow != null && rows.Contains(_kindRow)) _kindRow.Visible = !hideKind;
                    var count = rows.Length - (hideKind ? 1 : 0);
                    top = section.Arrange(top, width, LogicalToDeviceUnits(40 * count)) + LogicalToDeviceUnits(8);
                    var index = 0;
                    foreach (var control in rows)
                    {
                        if (hideKind && control == _kindRow) continue;
                        control.SetBounds(0, LogicalToDeviceUnits(index++ * 40), section.Body.Width, LogicalToDeviceUnits(32));
                    }
                }
            }
            finally { _inspector.ResumeContentLayout(true); }
        }

        private sealed class ReviewCanvas : Panel
        {
            internal ReviewCanvas()
            {
                DoubleBuffered = ResizeRedraw = true;
                BackColor = Theme.PanelStrong;
                Padding = new Padding(10);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (Width < 2 || Height < 2) return;
                var step = LogicalToDeviceUnits(20);
                using var dot = new SolidBrush(Theme.Mix(BackColor, Theme.Text, .1f));
                for (var y = Height / 2 % step; y < Height; y += step)
                    for (var x = Width / 2 % step; x < Width; x += step)
                        e.Graphics.FillRectangle(dot, x, y, 1, 1);
                using var pen = new Pen(Theme.Border);
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }

        private Button PartMenu()
        {
            var title = T("Assign part", "添加分类");
            var button = new SvgIconButton(SvgIconKind.Add) { Text = title, AccessibleName = title };
            Theme.StyleButton(button);
            _tips.SetToolTip(button, T("Assign selected frames to a part", "将选中的帧归入指定部件"));
            button.Click += (_, _) =>
            {
                var menu = new AnimatedContextMenuStrip();
                menu.Closed += (_, _) => menu.Dispose();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Add(string name)
                {
                    if (name.Length == 0 || !names.Add(name)) return;
                    menu.Items.Add(name.Replace("&", "&&"), null, (_, _) => AssignPart(name));
                }
                if (_append != null)
                    foreach (var part in _append.Parts) Add(part.Name);
                foreach (var part in new[] { T("Head", "头部"), T("Hands", "手部"), T("Torso", "躯体组"),
                    T("Body", "身体"), T("Feet", "脚部"), T("Waist", "腰部"), T("Hat", "帽子"),
                    T("Boots", "鞋靴"), T("Poses", "姿势") }) Add(part);
                menu.Items.Add(T("Custom part…", "自定义分类…"), null, (_, _) =>
                {
                    using var dialog = new NameEditor("", T("New part name", "自定义分类名称"));
                    if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Value.Length > 0) AssignPart(dialog.Value);
                });
                foreach (var row in Rows) Add(row.Part.Trim());
                menu.Show(button, new Point(0, button.Height));
            };
            return button;
        }

        private void AssignPart(string name)
        {
            foreach (var i in _selection) Rows[i].Part = name;
            BindSelection();
        }

        private Button ApplyButton(string title, Action run)
        {
            var button = new Button { Text = T("Apply", "应用"), AccessibleName = title };
            Theme.StyleButton(button);
            return BindCommand(button, title, run);
        }

        private Button Command(SvgIconKind icon, string title, Action run, bool iconOnly = false)
        {
            var button = new SvgIconButton(icon) { Text = iconOnly ? "" : title, AccessibleName = title,
                LogicalIconSize = iconOnly ? 22 : 0 };
            Theme.StyleToolbarButton(button);
            return BindCommand(button, title, run);
        }

        private Button BindCommand(Button button, string title, Action run)
        {
            _tips.SetToolTip(button, title);
            button.Font = Theme.UiFont(8.5f);
            button.Click += (_, _) =>
            {
                try { run(); }
                catch (Exception error) { ModernMessageDialog.Show(this, error.Message, Text); }
            };
            return button;
        }

        private void SelectRow(int index) => PickPose(index, Keys.None);

        private void SelectAllPoses()
        {
            _anchor = _focus = 0;
            _selection = Enumerable.Range(0, Rows.Count).ToArray();
            BindSelection();
        }

        private void PickPose(int index, Keys modifiers)
        {
            _focus = index;
            if (modifiers.HasFlag(Keys.Shift))
                _selection = Enumerable.Range(Math.Min(index, _anchor), Math.Abs(index - _anchor) + 1).ToArray();
            else
            {
                _anchor = index;
                if (modifiers.HasFlag(Keys.Control))
                {
                    var set = _selection.ToHashSet();
                    if (!set.Add(index) && set.Count > 1) set.Remove(index);
                    _selection = set.Order().ToArray();
                    if (!set.Contains(index)) _focus = _selection[0];
                }
                else _selection = [index];
            }
            BindSelection();
        }

        private void BindSelection()
        {
            var selected = _selection;
            var row = Current;
            _binding = true;
            var one = selected.Length == 1;
            _frameName.Enabled = one;
            _frameName.Text = one ? row.Label : "";
            _asset.Text = SingleCharacter ? _characterName : selected.All(i => Rows[i].Name == row.Name) ? row.Name : "";
            _part.Text = selected.All(i => Rows[i].Part == row.Part) ? row.Part : "";
            _kind.SelectedIndex = selected.All(i => Rows[i].Kind == row.Kind) ? (int)row.Kind : -1;
            _directed.Enabled = one;
            _directed.Checked = _angle.Enabled = one && row.Angle.HasValue;
            _angle.Value = row.Angle ?? 0;
            _stack.Enabled = !one;
            _split.Enabled = one && row.Layers.Length > 1;
            _up.Enabled = one && selected[0] > 0;
            _down.Enabled = one && selected[0] < Rows.Count - 1;
            _remove.Enabled = selected.Length < Rows.Count;
            BindLayers(0);
            RefreshStrip();
            RefreshImage();
        }

        private void BindLayers(int index)
        {
            _binding = true;
            _layer.Items.Clear();
            for (var i = 0; i < Current.Layers.Length; i++)
                _layer.Items.Add($"{i + 1} · {Current.Layers[i].Name}");
            _layer.SelectedIndex = index;
            BindLayer();
        }

        private void BindLayer()
        {
            _binding = true;
            var i = _layer.SelectedIndex;
            var single = _selection.Length == 1;
            _layer.Enabled = single;
            _front.Enabled = single && i > 0;
            _back.Enabled = single && i + 1 < Current.Layers.Length;
            _x.Enabled = _y.Enabled = single && Current.Layers.Length > 1;
            _x.Value = (decimal)Current.Layers[i].Shift.X;
            _y.Value = (decimal)Current.Layers[i].Shift.Y;
            _binding = false;
        }

        private void EditAngle()
        {
            if (_binding || _selection.Length != 1) return;
            Current.Angle = _directed.Checked ? (int)_angle.Value : null;
            _binding = true;
            _frameName.Text = Current.Label;
            _binding = false;
            RefreshStrip();
        }

        private void Edit(Action<CharacterIntake.Pose> change)
        {
            if (_binding) return;
            foreach (var index in _selection) change(Rows[index]);
            RefreshStrip();
        }

        private int[] Batch => _selection.Length > 1 ? _selection : _sequence;
        private CharacterPart? PreviousPart => _append?.Parts.FirstOrDefault(p =>
            p.Name.Equals(FocusedPart, StringComparison.OrdinalIgnoreCase));

        private void RefreshStrip()
        {
            var row = Current;
            _sequence = Enumerable.Range(0, Rows.Count).Where(i => (SingleCharacter || Rows[i].Kind == row.Kind &&
                string.Equals(Rows[i].Name.Trim(), row.Name.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                string.Equals(Rows[i].Part.Trim(), row.Part.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            var angles = _sequence.Select(i => Rows[i].Angle).ToArray();
            var labels = angles.Select((a, i) => a.HasValue ? $"{a}°" : $"{i + 1}").ToArray();
            var duplicate = angles.Concat(PreviousPart?.Frames.Select(f => f.Angle) ?? [])
                .OfType<int>().GroupBy(a => a == -180 ? 180 : a).Any(g => g.Count() > 1);
            var samePart = _selection.All(i => Array.BinarySearch(_sequence, i) >= 0);
            _applyAngles.Enabled = _applyNames.Enabled = samePart;
            _batch.Text = !samePart ? T("Assign a part first", "请先为选中帧分类")
                : _selection.Length > 1 ? T($"Batch · {Batch.Length} selected", $"批量应用到所选 {Batch.Length} 帧")
                : T($"Batch · {Batch.Length} in part", $"批量应用到本组 {Batch.Length} 帧");
            _title.Text = $"{(SingleCharacter ? _characterName : row.Name)}   /   {row.Part}";
            _count.Text = T($"{_selection.Length} of {Rows.Count} selected", $"已选 {_selection.Length} / {Rows.Count} 帧");
            var source = row.Layers[^1];
            _sourceLabel.Text = T($"Source   {source.Name}   ·   Frame {source.Frame + 1}   ·   Layers {row.Layers.Length}",
                $"来源   {source.Name}   ·   第 {source.Frame + 1} 帧   ·   {row.Layers.Length} 层");
            _tips.SetToolTip(_sourceLabel, _sourceLabel.Text);
            _hint.ForeColor = duplicate ? Theme.Warning : Theme.SecondaryText;
            _hint.Text = duplicate ? T("Angle already used. Check the part and angle.", "此分类有重复角度，请核对分类和角度，或将重叠图层叠为一帧。")
                : _selection.Length > 1 ? T("Assign a part, then apply angles and frame names.", "点「添加分类」指定部件，再在右侧应用角度和帧名。")
                : T("Ctrl / Shift to select frames. Use the arrows to reorder.", "Ctrl / Shift 多选后添加分类。单选一帧，用左右箭头调整顺序。");
            _dial.Bind(labels, angles, Array.IndexOf(_sequence, _focus), (_, _) => _artwork);
            _strip.Bind(Rows.Select(p => p.Angle is int a && p.Label != $"{a}°"
                ? $"{a}° · {p.Label}" : p.Label).ToArray(), _focus, (i, _) =>
            {
                var pose = Rows[i];
                if (_thumbs.TryGetValue(pose, out var cached)) return cached;
                if (_thumbs.Count >= 48)
                {
                    var key = _thumbs.Keys.First();
                    _thumbs.Remove(key, out var stale);
                    stale?.Dispose();
                }
                return _thumbs[pose] = Render(pose, LogicalToDeviceUnits(236));
            });
        }

        private Bitmap? Render(CharacterIntake.Pose pose, int size)
        {
            try
            {
                var frame = pose.Compose();
                return RenderArtwork(_source, frame.Stack?.Symbol ?? _symbols[frame.SymbolId],
                    frame.Frame, size, draftSymbol: frame.Stack != null);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Error("Character intake preview", error);
                return null;
            }
        }

        private void RefreshImage()
        {
            if (_thumbs.Remove(Current, out var stale)) stale?.Dispose();
            _strip.Invalidate();
            var old = _artwork;
            _artwork = Render(Current, LogicalToDeviceUnits(540));
            _dial.Invalidate();
            old?.Dispose();
        }

        private void MovePose(int delta)
        {
            var i = _selection[0];
            (Rows[i], Rows[i + delta]) = (Rows[i + delta], Rows[i]);
            SelectRow(i + delta);
        }

        private void MoveLayer(int delta)
        {
            var i = _layer.SelectedIndex;
            var layers = Current.Layers;
            (layers[i], layers[i + delta]) = (layers[i + delta], layers[i]);
            BindLayers(i + delta);
            RefreshStrip();
            RefreshImage();
        }

        private void ShiftLayer()
        {
            if (_binding) return;
            var i = _layer.SelectedIndex;
            Current.Layers[i] = Current.Layers[i] with { Shift = new((float)_x.Value, (float)_y.Value) };
            RefreshImage();
        }

        private void Arrange()
        {
            if (!_applyAngles.Enabled || !CommitNumericDrafts(DialogContent)) return;
            var poses = Batch.Select(i => Rows[i]).ToArray();
            switch (_layout.SelectedIndex)
            {
                case 0:
                    CharacterIntake.ArrangeRange(poses, (int)_from.Value, (int)_to.Value);
                    break;
                case 1:
                case 2:
                    if (poses.Length > (_layout.SelectedIndex == 2 ? 360 : 181))
                        throw new InvalidDataException(T("Too many frames for distinct angles.", "帧数太多，无法为每帧分配不同角度。"));
                    CharacterIntake.Arrange(poses, _layout.SelectedIndex == 2);
                    break;
                case 3:
                    var angles = poses.Select(p => p.Angle).Reverse().ToArray();
                    for (var i = 0; i < poses.Length; i++) poses[i].Angle = angles[i];
                    break;
                case 4:
                    foreach (var pose in poses) pose.Angle = null;
                    break;
            }
            _pendingAngles = false;
            BindSelection();
        }

        private void ApplyNames()
        {
            if (!_applyNames.Enabled || !CommitNumericDrafts(DialogContent)) return;
            var indices = Batch;
            if (_naming.SelectedIndex != 0 && indices.Any(i => Rows[i].Angle == null))
                throw new InvalidDataException(T("Apply angles to these frames first.", "请先为这些帧应用角度。"));
            var start = (PreviousPart?.Frames.Length ?? 0) + 1;
            var names = indices.Select((index, i) =>
            {
                var angle = $"{Rows[index].Angle}°";
                var value = _naming.SelectedIndex == 0 ? $"{start + i:D2}" : angle;
                return _naming.SelectedIndex == 2 ? angle : (_prefix.Text + value + _suffix.Text).Trim();
            }).ToArray();
            if (names.Any(name => name.Length > DrawingObjectSymbolPackage.MaxSymbolNameLength))
                throw new InvalidDataException(T("Shorten the name or suffix.", "请缩短名称或后缀。"));
            for (var i = 0; i < names.Length; i++) Rows[indices[i]].CustomLabel = names[i];
            _pendingNames = false;
            BindSelection();
        }

        private bool Confirm()
        {
            if ((_pendingAngles || _pendingNames) && ModernMessageDialog.Show(this,
                T("Some batch settings haven't been applied. Import only the changes shown on the thumbnails?",
                    "有角度或命名设置尚未点「应用」。仅导入缩略图中已生效的结果吗？"),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return false;
            try { Result = _intake.Confirm(SingleCharacter ? _characterName : null, _append); return true; }
            catch (Exception error)
            {
                ModernMessageDialog.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                _binding = true;
                if (_scope.Parent == null) _scope.Dispose();
                _tips.Dispose();
                _dial.Bind([], [], -1, null);
                _artwork?.Dispose();
                foreach (var image in _thumbs.Values) image?.Dispose();
                _thumbs.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
