namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    // Implemented by engine-owned code only; no external code or files are loaded here.
    partial void AddNativeExtensionCommands(ToolStripMenuItem extensions);
    partial void CreateNativeExtensionInspector(ref Control? panel);
    partial void RefreshNativeExtensionInspector();
    partial void CreateNativeEnvironmentInspector(ref Control? panel);
    partial void CreateNativeParticleInspector(ref Control? panel);
    partial void RefreshNativeEnvironmentInspector();
    partial void ResolveNativeMoonTexture(int phase, ref BitmapImageRaster? texture);
    partial void RefreshNativeExtensionChunkOutline();
    partial void HandleNativeExtensionStageClick(MouseEventArgs e, ref bool handled);
    partial void HandleNativeExtensionStageDoubleClick(MouseEventArgs e, ref bool handled);
    partial void OpenNativeExtensionChunk(SceneDefinition scene, SceneBlockChunk chunk);
    partial void CloseNativeExtensionChunk(bool restoreTimeline, ref bool handled);
    partial void HandleNativeExtensionStagePointerMove(MouseEventArgs e, ref bool handled);
    partial void HandleNativeExtensionStagePointerUp(MouseEventArgs e, ref bool handled);
    partial void HandleNativeExtensionStagePointerLeave();
    partial void CommitNativeExtensionPointerSession();
    partial void HandleNativeExtensionKey(Keys key, ref bool handled);
    partial void ClearNativeExtensionSelection();
    partial void ConfigureNativeExtensionToolPanel(ToolContextPanel panel);
    partial void AddNativeExtensionToolbarOptions(FlowLayoutPanel tools);
    partial void RefreshNativeExtensionToolbarOptions();
    // Core tool routing asks the extension whether its own tools are usable right now, so the
    // workspace tool list never has to know which scene type supplies them.
    partial void QueryNativeExtensionToolContext(ref bool available);

    private bool IsNativeExtensionToolContext()
    {
        var available = false;
        QueryNativeExtensionToolContext(ref available);
        return available;
    }

    private void OpenVaultBlockChunk(SceneDefinition scene, SceneBlockChunk chunk) => OpenNativeExtensionChunk(scene, chunk);

    private bool CloseNativeExtensionChunk(bool restoreTimeline)
    {
        var handled = false;
        CloseNativeExtensionChunk(restoreTimeline, ref handled);
        return handled;
    }

    partial void InstallNativeExtensionPackage(string path, ref bool installed);
    partial void QueryNativeExtensionInstalled(ref bool installed);

    internal static bool IsPluginPackagePath(string path) =>
        string.Equals(Path.GetExtension(path), ".V2DPlugin", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase);

    private void ShowExtensionImportDialog(IWin32Window owner)
    {
        using var dialog = new Form
        {
            Text = UiLocalization.T("Import Extension…"),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(420, 145),
            BackColor = Theme.Panel,
            ForeColor = Theme.Text,
            AllowDrop = true
        };
        var dropArea = new Label
        {
            Text = UiLocalization.T("Drop a .V2DPlugin or legacy .zip here"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            AllowDrop = true
        };
        var browse = new Button { Text = UiLocalization.T("Browse..."), Dock = DockStyle.Bottom, Height = 36 };
        Theme.StyleButton(browse);
        dialog.Controls.Add(dropArea);
        dialog.Controls.Add(browse);
        dialog.AcceptButton = browse;

        var importing = false;
        async Task ImportAsync(string path)
        {
            if (importing) return;
            importing = true;
            browse.Enabled = false;
            dropArea.Text = UiLocalization.T("Installing extension...");
            try
            {
                using var archiveLock = File.OpenRead(path);
                if (await Task.Run(() => PluginStore.IsPluginZip(path)))
                {
                    InstalledPlugin plugin;
                    try
                    {
                        plugin = await Task.Run(() => PluginStore.Default.Install(path));
                    }
                    catch (PluginConflictException conflict)
                    {
                        var current = conflict.Existing.Manifest;
                        var incoming = conflict.Incoming;
                        var prompt = PluginUi.Text("Replace this local plugin? The publisher is unverified.",
                            "要替换这个本地插件吗？发布者身份未经验证。");
                        if (ModernMessageDialog.Show(dialog,
                            $"{prompt}\n{current.Id}\n{current.Name}  {current.Version} → {incoming.Name}  {incoming.Version}",
                            dialog.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                            != DialogResult.Yes) return;
                        plugin = await Task.Run(() => PluginStore.Default.Install(path, replace: true));
                    }
                    var message = plugin.Enabled
                        ? PluginUi.Text("Installed for this user. It will stay available in Extensions after restart.",
                            "已安装到当前用户的「扩展」菜单，重启后无需再次导入。")
                        : PluginUi.Text("Installed. The plugin remains disabled.", "安装完成，插件仍处于停用状态。");
                    ModernMessageDialog.Show(dialog, PluginUi.Name(plugin.Manifest) + "\n" + message, dialog.Text);
                    importing = false;
                    dialog.DialogResult = DialogResult.OK;
                    return;
                }
                var installed = await Task.Run(() =>
                {
                    var result = false;
                    InstallNativeExtensionPackage(path, ref result);
                    return result;
                });
                ModernMessageDialog.Show(dialog, UiLocalization.T(installed
                        ? "Extension installed. Restart the editor to use it."
                        : "This build does not support extension packages."),
                    dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (installed)
                {
                    importing = false;
                    dialog.DialogResult = DialogResult.OK;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException
                or System.Text.Json.JsonException or NotSupportedException or ArgumentException)
            {
                ModernMessageDialog.Show(dialog,
                    UiLocalization.T("Could not install the plugin package.") + Environment.NewLine + exception.Message,
                    dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                importing = false;
                browse.Enabled = true;
                dropArea.Text = UiLocalization.T("Drop a .V2DPlugin or legacy .zip here");
            }
        }

        static string? GetDroppedPackage(IDataObject? data) =>
            data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths
            && IsPluginPackagePath(paths[0]) ? paths[0] : null;

        foreach (var target in new Control[] { dialog, dropArea, browse })
        {
            target.AllowDrop = true;
            target.DragEnter += (_, args) => args.Effect = !importing && GetDroppedPackage(args.Data) is not null
                ? args.AllowedEffect & DragDropEffects.Copy : DragDropEffects.None;
            target.DragDrop += async (_, args) =>
            {
                if (GetDroppedPackage(args.Data) is { } path) await ImportAsync(path);
            };
        }
        browse.Click += async (_, _) =>
        {
            using var picker = new OpenFileDialog
            {
                Filter = UiLocalization.T("Plugin packages (*.V2DPlugin, *.zip)|*.V2DPlugin;*.zip"),
                DefaultExt = "V2DPlugin"
            };
            if (picker.ShowDialog(dialog) == DialogResult.OK) await ImportAsync(picker.FileName);
        };
        dialog.FormClosing += (_, args) => args.Cancel = importing;
        dialog.ShowDialog(owner);
    }
}
