using Vector2D.ExtensionContracts;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private void ShowPluginManager()
    {
        using var dialog = new PluginManagerDialog(PluginStore.Default, ShowExtensionImportDialog);
        dialog.ShowDialog(this);
    }

    private void AttachPluginMenu(ToolStripMenuItem extensions)
    {
        var dynamicItems = new List<ToolStripItem>();
        extensions.DropDownOpening += (_, _) =>
        {
            foreach (var item in dynamicItems)
            {
                extensions.DropDownItems.Remove(item);
                item.Dispose();
            }
            dynamicItems.Clear();
            foreach (var plugin in PluginStore.Default.List().Where(p => p.Enabled).OrderBy(p => p.Manifest.Id))
            {
                if (dynamicItems.Count == 0) dynamicItems.Add(new ToolStripSeparator());
                dynamicItems.Add(BuildPluginMenu(plugin));
            }
            extensions.DropDownItems.AddRange(dynamicItems.ToArray());
        };
    }

    private ToolStripMenuItem BuildPluginMenu(InstalledPlugin plugin)
    {
        static string Escape(string text) => text.Replace("&", "&&");
        var m = plugin.Manifest;
        var menu = new ToolStripMenuItem { ToolTipText = $"{m.Id}  v{m.Version}" };
        UiLocalization.SetDataText(menu, Escape(PluginUi.Name(m)));
        void Run(Action action)
        {
            try
            {
                if (CodexEditorBusy())
                    throw new InvalidOperationException(PluginUi.Text("Finish the current edit first.", "请先完成当前编辑。"));
                action();
            }
            catch (Exception error)
            {
                AppLog.Error($"Plugin action failed: {m.Id}", error);
                ModernMessageDialog.Show(this, error.Message, PluginUi.Name(m), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        foreach (var command in m.Commands)
        {
            var item = new ToolStripMenuItem();
            UiLocalization.SetDataText(item, Escape(PluginUi.Title(command)) + "…");
            item.Click += (_, _) => Run(() => PreviewPluginCommand(m, command));
            menu.DropDownItems.Add(item);
        }

        if (m.Images.Length > 0)
        {
            menu.DropDownItems.Add(PluginUi.Text("Import images into library…", "将图片导入素材库…"), null,
                (_, _) => Run(() => ImportImageAssetsFromFiles(
                    m.Images.Select(name => Path.Combine(plugin.Directory, name)).ToArray())));
        }
        if (m.Colors.Length > 0)
        {
            var palette = new ToolStripMenuItem(PluginUi.Text("Brush colors", "笔刷配色"));
            foreach (var hex in m.Colors)
            {
                var color = ColorTranslator.FromHtml(hex);
                var swatch = new Bitmap(16, 16);
                using (var graphics = Graphics.FromImage(swatch)) graphics.Clear(color);
                var item = palette.DropDownItems.Add(hex, swatch,
                    (_, _) => Run(() => _materialEditor.SetFillColorForBrush(color)));
                item.Disposed += (_, _) => swatch.Dispose();
            }
            menu.DropDownItems.Add(palette);
        }
        return menu;
    }

    private void PreviewPluginCommand(PluginManifest manifest, PluginCommand command)
    {
        StopPlayback();
        var drawing = IsDrawingWorkspaceContext ? ActiveDrawingObject()?.Scene : null;
        var scene = IsSceneWorkspaceSelected && IsSceneCompositionContext() && ReferenceEquals(_timeline.Context, ActiveScene())
            ? ActiveScene() : null;
        if (drawing is not null && !ReferenceEquals(drawing, _scene) || drawing is null && scene is null)
            throw new InvalidOperationException(PluginUi.Text("Open a drawing or the main scene timeline first.",
                "请先打开绘图或场景主时间轴。"));

        PluginLayer[] Read() => drawing is not null ? PluginLayerPlan.Read(drawing) : PluginLayerPlan.Read(scene!);
        var layers = Read();
        using var dialog = new PluginCommandDialog(manifest, command, layers);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Edits.Length == 0) return;
        if (CodexEditorBusy() || !layers.SequenceEqual(Read())
            || (drawing is not null
                ? !IsDrawingWorkspaceContext || !ReferenceEquals(_scene, drawing)
                : !IsSceneCompositionContext() || !ReferenceEquals(ActiveScene(), scene) || !ReferenceEquals(_timeline.Context, scene)))
            throw new InvalidOperationException(PluginUi.Text("The timeline changed. Preview the command again.",
                "时间轴已变化，请重新预览命令。"));

        if (drawing is not null) ApplyPluginDrawingEdits(drawing, dialog.Edits);
        else ApplyPluginSceneEdits(scene!, dialog.Edits);
        CodexDocumentRefreshLayers(sceneContext: drawing is null, selectModelActive: command.Action == "createLayer");
    }

    private void ApplyPluginDrawingEdits(VectorScene drawing, PluginLayerEdit[] edits)
    {
        var snapshot = drawing.CreateSnapshot();
        try
        {
            var positions = Enumerable.Range(0, drawing.LayerCount).ToDictionary(i => drawing.LayerIds[i]);
            foreach (var edit in edits)
            {
                if (edit.Source is null)
                {
                    if ((uint)drawing.AddLayer(edit.Name) >= drawing.LayerCount) throw PluginChangeFailed();
                    continue;
                }
                var index = positions[edit.Source.Id];
                if (drawing.IsLayerEffectivelyLocked(index) || !(edit.Name != edit.Source.Name
                    ? drawing.RenameLayer(index, edit.Name)
                    : drawing.SetLayerVisible(index, edit.Visible))) throw PluginChangeFailed();
            }
        }
        catch
        {
            drawing.RestoreSnapshot(snapshot);
            throw;
        }
        PushUndoSnapshot(snapshot);
    }

    private void ApplyPluginSceneEdits(SceneDefinition scene, PluginLayerEdit[] edits)
    {
        var timeline = scene.Timeline.CreateSnapshot();
        var layers = scene.CreateLayerSnapshot();
        try
        {
            // A command contributes exactly one kind of operation.
            if (edits is [{ Source: null } creation])
            {
                if (!_project.TryAddSceneLayer(scene.Id, creation.Name, out _)) throw PluginChangeFailed();
            }
            else if (edits[0].Name != edits[0].Source?.Name)
            {
                var names = edits.ToDictionary(edit => edit.Source!.Id, edit => edit.Name);
                if (!_project.TryRenameSceneLayers(scene, names)) throw PluginChangeFailed();
            }
            else
            {
                foreach (var edit in edits)
                    if (!scene.SetLayerVisible(edit.Source!.Id, edit.Visible)) throw PluginChangeFailed();
            }
        }
        catch
        {
            scene.RestoreLayerSnapshot(layers);
            scene.Timeline.RestoreSnapshot(timeline);
            throw;
        }
        PushSceneTimelineUndo(scene, timeline, layers);
    }

    private static InvalidOperationException PluginChangeFailed() =>
        new(PluginUi.Text("Could not apply the layer changes.", "无法应用图层更改。"));
}
