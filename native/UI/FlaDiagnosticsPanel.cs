using System.Text;

namespace VectorAnimationEngine;

internal sealed class FlaDiagnosticsPanel : UserControl
{
    private readonly Label _title = Caption(32);
    private readonly Label _status = Caption(52);
    private readonly Label _summary = Caption(68);
    private readonly Label _detail = Caption(66);
    private readonly Button _start = new() { Dock = DockStyle.Top, Height = Theme.ControlHeight };
    private readonly Button _copy = new() { Dock = DockStyle.Bottom, Height = Theme.ControlHeight };
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, ShowNodeToolTips = true, Indent = 12 };
    private readonly ComboBox _pick = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly List<NavigationFrame>[] _frames = [[], [], []];
    private Size _viewport;
    private int _progress;
    private int _action;
    private string? _message;
    internal event EventHandler? StartRequested;
    internal bool Running { get; private set; }
    internal bool IsCancelInput(Message message) =>
        message.HWnd == _start.Handle && (message.Msg == 0x201 || message.Msg == 0x100 && (Keys)message.WParam is Keys.Space or Keys.Enter);
    internal const int Steps = 24;
    internal static string L(string en, string zh) =>
        UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese ? zh : en;

    private static Label Caption(int height) => new()
    {
        Dock = DockStyle.Top, Height = height, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true, ForeColor = Theme.PanelSecondaryText, UseMnemonic = false
    };

    internal FlaDiagnosticsPanel()
    {
        Dock = DockStyle.Fill;
        Visible = false;
        BackColor = Theme.Panel;
        Padding = new Padding(4, 0, 6, 8);
        _title.Font = Theme.UiFont(10, FontStyle.Bold);
        _title.ForeColor = Theme.Text;
        _detail.Dock = DockStyle.Bottom;
        Theme.StylePrimaryButton(_start);
        Theme.StyleStandardButton(_copy);
        Theme.StyleComboBox(_pick);
        Theme.StyleTreeView(_tree, useCustomExpandButtons: true);
        Controls.AddRange([_tree, _detail, _copy, _summary, _pick, _status, _start, _title]);
        _start.Click += (_, _) => StartRequested?.Invoke(this, EventArgs.Empty);
        _pick.SelectedIndexChanged += (_, _) => ShowTrace();
        _tree.AfterSelect += (_, _) => Describe();
        _tree.NodeMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && e.X >= e.Node.Bounds.Left && e.Node.Nodes.Count > 0)
                e.Node.Toggle();
        };
        _copy.Click += (_, _) => CopyTrace();
        UiLocalization.LanguageChanged += RefreshLabels;
        RefreshLabels();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) UiLocalization.LanguageChanged -= RefreshLabels;
        base.Dispose(disposing);
    }

    private static string ActionName(int index) => index switch
    {
        0 => L("Pan", "平移"),
        1 => L("Zoom in", "放大"),
        _ => L("Zoom out", "缩小")
    };

    private void RefreshLabels()
    {
        _title.Text = UiLocalization.T("FLA performance");
        _start.Text = Running ? L("Cancel", "取消诊断") : L("Start diagnostics", "开始诊断");
        _copy.Text = L("Copy call tree", "复制调用树");
        _tree.AccessibleName = L("Timed call tree", "计时调用树");
        _pick.AccessibleName = L("Action and frame", "操作和帧");
        _pick.Visible = _summary.Visible = _tree.Visible = _detail.Visible = _copy.Visible =
            !Running && _frames[0].Count == Steps && _frames[2].Count == Steps;
        if (Running) Progress(_action, _progress);
        else if (_frames[2].Count == Steps)
        {
            _status.Text = $"{_viewport.Width} × {_viewport.Height}  ·  {Steps} " + L("frames per action", "帧 / 操作")
                + "\n" + L("Click a method to expand its callees.", "点击方法展开下一级调用，按耗时排序。");
            var index = _pick.SelectedIndex;
            _pick.Items.Clear();
            for (var action = 0; action < 3; action++)
            {
                var prefix = ActionName(action) + "  ·  ";
                _pick.Items.Add(prefix + L("All frames", "全部帧"));
                _pick.Items.Add(prefix + L("Slowest frame", "最慢帧"));
                for (var frame = 0; frame < Steps; frame++)
                    _pick.Items.Add($"{prefix}#{frame + 1}   {_frames[action][frame].Trace.Milliseconds:F2} ms");
            }
            _pick.SelectedIndex = Math.Max(0, index);
        }
        else _status.Text = _message ?? L("Automatically pan and zoom the current 2D view, then restore it.",
            "自动平移、放大和缩小当前二维画布，结束后恢复视图。");
    }

    internal void Start(Size viewport)
    {
        Running = true;
        _viewport = viewport;
        _progress = 0;
        _action = 0;
        _message = null;
        _pick.Items.Clear();
        _tree.Nodes.Clear();
        foreach (var frames in _frames) frames.Clear();
        RefreshLabels();
    }

    private void Progress(int action, int value)
    {
        _action = action;
        _progress = value;
        _status.Text = $"{ActionName(action)}   ·   {value} / {3 * Steps}";
    }

    internal void Record(int action, NavigationFrame frame)
    {
        _frames[action].Add(frame);
        Progress(action, _progress + 1);
    }

    internal void Finish(string? message)
    {
        Running = false;
        _message = message;
        if (message != null) foreach (var frames in _frames) frames.Clear();
        RefreshLabels();
    }

    private void ShowTrace()
    {
        if (_pick.SelectedIndex < 0) return;
        int action = _pick.SelectedIndex / (Steps + 2), mode = _pick.SelectedIndex % (Steps + 2);
        var frames = _frames[action];
        var times = frames.Select(f => f.Trace.Milliseconds).Order().ToArray();
        int worst = frames.IndexOf(frames.MaxBy(f => f.Trace.Ticks)!);
        var selected = mode == 1 ? worst : mode - 2;
        var source = selected < 0 ? frames : new List<NavigationFrame> { frames[selected] };
        var root = new NavigationTrace(ActionName(action));
        foreach (var frame in source) root.Add(frame.Trace);
        _summary.Text = $"{L("Mean", "平均")} {times.Average():F2}   P95 {times[(int)Math.Ceiling(Steps * .95) - 1]:F2} ms\n"
            + $"{L("Max", "最慢")} #{worst + 1}  {times[^1]:F2} ms   ·   {string.Join("/", source.Select(f => f.Backend).Distinct())}\n"
            + $"{L("Drawn", "绘制对象")} {source.Min(f => f.Drawn)}–{source.Max(f => f.Drawn)}   ·   {L("Total", "合计")} {root.Milliseconds:F2} ms";
        _tree.BeginUpdate();
        try
        {
            _tree.Nodes.Clear();
            TreeNode MakeNode(NavigationTrace trace)
            {
                var percent = 100d * trace.Ticks / Math.Max(1, root.Ticks);
                var node = new TreeNode($"{percent:F1}%  {trace.Name}") { Tag = trace, ToolTipText = trace.Name };
                foreach (var child in trace.Children) node.Nodes.Add(MakeNode(child));
                return node;
            }
            var top = MakeNode(root);
            _tree.Nodes.Add(top);
            top.Expand();
            _tree.SelectedNode = top;
            Describe();
        }
        finally { _tree.EndUpdate(); }
    }

    private void Describe()
    {
        if (_tree.SelectedNode?.Tag is not NavigationTrace trace) return;
        _detail.Text = $"{trace.Name}  × {trace.Calls}\n{L("Inclusive", "含下级")} {trace.Milliseconds:F3} ms\n"
            + $"{L("Outside timed children", "未细分")} {trace.SelfMilliseconds:F3} ms";
    }

    private void CopyTrace()
    {
        if (_tree.Nodes.Count == 0) return;
        var text = new StringBuilder().AppendLine(_pick.Text).AppendLine(_summary.Text);
        void Write(TreeNode node)
        {
            var trace = (NavigationTrace)node.Tag!;
            text.Append(' ', node.Level * 2).AppendLine($"{node.Text}  {trace.Milliseconds:F3} ms  self={trace.SelfMilliseconds:F3} ms  ×{trace.Calls}");
            foreach (TreeNode child in node.Nodes) Write(child);
        }
        Write(_tree.Nodes[0]);
        try { Clipboard.SetText(text.ToString()); _copy.Text = L("Copied", "已复制"); }
        catch (System.Runtime.InteropServices.ExternalException) { _copy.Text = L("Clipboard busy. Retry", "剪贴板忙，请重试"); }
    }
}
