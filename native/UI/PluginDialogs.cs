using Vector2D.ExtensionContracts;
using static VectorAnimationEngine.PluginUi;

namespace VectorAnimationEngine;

internal static class PluginUi
{
    internal static string Text(string en, string zh) =>
        UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese && !string.IsNullOrEmpty(zh) ? zh : en;

    internal static string Name(PluginManifest manifest) => Text(manifest.Name, manifest.NameZh);
    internal static string Title(PluginCommand command) => Text(command.Title, command.TitleZh);

    internal static Label Caption(string text) => new()
    {
        Text = text, UseMnemonic = false, Dock = DockStyle.Top, ForeColor = Theme.Text,
        Height = Theme.ControlHeight, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
    };
}

internal sealed class PluginManagerDialog : ModernDialogForm
{
    private readonly ListBox _list = new() { Dock = DockStyle.Left, Width = 252 };
    private readonly Label _title = Caption("");
    private readonly ModernTextInput _details = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true };
    private readonly Button _toggle;
    private readonly Button _rollback;
    private readonly Button _remove;
    private readonly PluginStore _store;
    private IReadOnlyList<InstalledPlugin> _plugins = [];
    private InstalledPlugin? Selected => (uint)_list.SelectedIndex < _plugins.Count ? _plugins[_list.SelectedIndex] : null;

    internal PluginManagerDialog(PluginStore store, Action<IWin32Window> install)
        : base(PluginUi.Text("Plugin Manager", "插件管理器"), new Size(800, 480))
    {
        _store = store;
        Theme.StyleListBox(_list, localizeItems: false);
        _list.AccessibleName = PluginUi.Text("Installed plugins", "已安装插件");
        _details.AccessibleName = PluginUi.Text("Plugin details", "插件详情");
        _list.SelectedIndexChanged += (_, _) => Describe();
        var column = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 0, 0) };
        _title.ForeColor = Theme.AccentLabel;
        column.Controls.Add(_details);
        column.Controls.Add(_title);
        DialogContent.Controls.Add(column);
        DialogContent.Controls.Add(_list);
        DialogContent.Controls.Add(Caption(PluginUi.Text(
            "Local plugins  ·  Open enabled plugins from Extensions. Minecraft Scene has its own menu.",
            "本地插件  ·  启用后从「扩展」菜单打开。MC 场景仍在原有子菜单中管理。")));

        CancelButton = AddDialogAction(UiLocalization.T("Close"), DialogResult.Cancel);
        Button ActionButton(string caption, Action handler, DialogActionStyle style = DialogActionStyle.Secondary)
        {
            var button = AddDialogAction(caption, DialogResult.None, style, () =>
            {
                try { handler(); }
                catch (Exception error)
                {
                    AppLog.Error("Plugin manager", error);
                    ModernMessageDialog.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                RefreshList();
                return false;
            });
            button.AutoSize = true;
            return button;
        }

        _remove = ActionButton(PluginUi.Text("Uninstall", "卸载"), () =>
        {
            if (Selected is not { } item) return;
            if (ModernMessageDialog.Show(this, PluginUi.Text("Remove this plugin and its previous version?",
                "要移除此插件和保留的上一版本吗？") + "\n" + item.Manifest.Id, Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                _store.Remove(item.Manifest.Id);
        }, DialogActionStyle.Danger);
        _rollback = ActionButton(PluginUi.Text("Roll back", "回退版本"), () =>
        {
            if (Selected is not { PreviousVersion: { } previous } item) return;
            if (ModernMessageDialog.Show(this, $"{item.Manifest.Id}\n{item.Manifest.Version} → {previous}",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                _store.Rollback(item.Manifest.Id);
        });
        _toggle = ActionButton("", () =>
        {
            if (Selected is { } item) _store.SetEnabled(item.Manifest.Id, !item.Enabled);
        });
        ActionButton(PluginUi.Text("Install / Update…", "安装或更新…"), () => install(this), DialogActionStyle.Primary);
        RefreshList();
    }

    private void RefreshList()
    {
        var id = Selected?.Manifest.Id;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            _plugins = _store.List().OrderBy(item => PluginUi.Name(item.Manifest)).ToArray();
            foreach (var item in _plugins)
                _list.Items.Add((item.Enabled ? "" : PluginUi.Text("[Off] ", "[停用] "))
                    + PluginUi.Name(item.Manifest) + "   " + item.Manifest.Version);
            if (_plugins.Count > 0) _list.SelectedIndex = Math.Max(0, _plugins.ToList().FindIndex(p => p.Manifest.Id == id));
            Describe();
        }
        finally { _list.EndUpdate(); }
    }

    private void Describe()
    {
        var item = Selected;
        _toggle.Enabled = _remove.Enabled = item is not null;
        _rollback.Enabled = item?.PreviousVersion is not null;
        _toggle.Text = item?.Enabled == true ? PluginUi.Text("Disable", "停用") : PluginUi.Text("Enable", "启用");
        if (item is null)
        {
            _title.Text = PluginUi.Text("No local plugins", "尚未安装本地插件");
            _details.Text = PluginUi.Text("Choose Install / Update to import a .V2DPlugin or legacy .zip file. Plugins remain installed after restart.",
                "点击「安装或更新」，选择 .V2DPlugin 或旧版 .zip 文件。重启后无需再次导入。");
            return;
        }

        var m = item.Manifest;
        _title.Text = PluginUi.Name(m) + "   v" + m.Version;
        _details.Text = string.Join(Environment.NewLine, new[]
        {
            m.Id + "   ·   API " + m.ApiVersion,
            PluginUi.Text("Author (unverified)   ", "作者（未经验证）   ") + (m.Author.Length > 0 ? m.Author : "—"),
            PluginUi.Text("Previous version   ", "上一版本   ") + (item.PreviousVersion ?? "—"),
            "",
            PluginUi.Text(m.Description, m.DescriptionZh),
            "",
            PluginUi.Text($"Images   {m.Images.Length}     Colors   {m.Colors.Length}",
                $"图片   {m.Images.Length}     配色   {m.Colors.Length}"),
            PluginUi.Text("Layer commands", "图层命令") + "   " + m.Commands.Length
        }.Concat(m.Commands.Select(c => "  •  " + Title(c))));
    }
}

internal sealed class PluginCommandDialog : ModernDialogForm
{
    internal PluginLayerEdit[] Edits { get; private set; } = [];

    internal PluginCommandDialog(PluginManifest plugin, PluginCommand command, PluginLayer[] layers)
        : base(PluginUi.Name(plugin) + "  /  " + Title(command), new Size(620, 460))
    {
        ModernTextInput? input = null;
        var summary = Caption("");
        var preview = new ListBox { Dock = DockStyle.Fill, AccessibleName = PluginUi.Text("Preview", "预览") };
        Theme.StyleListBox(preview, localizeItems: false);
        DialogContent.Controls.Add(preview);
        DialogContent.Controls.Add(summary);
        if (command.Input.Length > 0)
        {
            input = new ModernTextInput { Text = command.DefaultText, MaxLength = 80, Dock = DockStyle.Top,
                AccessibleName = PluginUi.Text(command.Input, command.InputZh) };
            DialogContent.Controls.Add(input);
            DialogContent.Controls.Add(Caption(input.AccessibleName));
        }
        CancelButton = AddDialogAction(UiLocalization.T("Cancel"), DialogResult.Cancel);
        var apply = AddDialogAction(PluginUi.Text("Apply", "应用"), DialogResult.OK, DialogActionStyle.Primary);
        AcceptButton = apply;

        void UpdatePreview()
        {
            preview.BeginUpdate();
            try
            {
                preview.Items.Clear();
                Edits = PluginLayerPlan.Build(command, input?.Text ?? "", layers);
                var count = Edits.Length;
                summary.Text = count == 0 ? PluginUi.Text("No changes. Locked layers are skipped.", "没有可应用的更改。已跳过锁定的图层。")
                    : PluginUi.Text($"Changes to {count} layer(s)  ·  One undo step", $"将修改 {count} 个图层  ·  可一次撤销");
                foreach (var edit in Edits.Take(200))
                    preview.Items.Add(edit.Source is null ? "+  " + edit.Name
                        : edit.Source.Name + "   →   " + (edit.Source.Visible == edit.Visible ? edit.Name
                            : edit.Visible ? PluginUi.Text("Show", "显示") : PluginUi.Text("Hide", "隐藏")));
                if (count > 200) preview.Items.Add(PluginUi.Text("Only the first 200 changes are shown.", "仅预览前 200 项。"));
            }
            catch (InvalidDataException error)
            {
                summary.Text = error.Message;
                Edits = [];
            }
            finally { preview.EndUpdate(); }
            apply.Enabled = Edits.Length > 0;
        }
        if (input is not null) input.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }
}
