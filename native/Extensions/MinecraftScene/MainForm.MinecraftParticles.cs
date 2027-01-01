using Cell = VectorAnimationEngine.SceneBlockGrid.Cell;
using CellEdit = VectorAnimationEngine.MinecraftBlockEditing.CellEdit;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private McParticlePanel? _particles;
    private string? _particleLayerId;
    private (SceneBlockChunkTimeline Editor, int Frame, Cell Cell)? _particleTarget;
    private bool _changingParticles;

    private static string ParticleText(string english, string chinese) =>
        UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese ? chinese : english;

    partial void CreateNativeParticleInspector(ref Control? panel)
    {
        var view = new McParticlePanel();
        _particles = view;
        panel = view;
        view.EffectSelected += id => { _particleLayerId = id; RefreshParticleInspector(); };
        view.AddRequested += settings => AddParticles(settings, false);
        view.BindRequested += settings => AddParticles(settings, true);
        view.BreakRequested += RequestBlockBreak;
        view.UpdateRequested += settings => EditParticles(settings, false);
        view.BakeRequested += () => EditParticles(null, false);
        view.DeleteRequested += () => EditParticles(null, true);
        view.AddColliderRequested += () => SetParticleColliders(false);
        view.ClearCollidersRequested += () => SetParticleColliders(true);
        view.VisibleChanged += (_, _) => { if (view.Visible) RefreshParticleInspector(); };
    }

    private void RememberParticleTarget(Cell cell)
    {
        if (_minecraftChunkEditor is not { } editor) return;
        if (_minecraftSelection.HasValue) ClearNativeExtensionSelection();
        _particleTarget = (editor, _frame, cell);
        _stage.SetBlockSelection(editor.Grid, new(cell.X, cell.Y, 1, 1), cell.Depth);
    }

    private void ClearParticleTarget()
    {
        if (!_particleTarget.HasValue) return;
        _particleTarget = null;
        _stage.SetBlockSelection(null, default, -1);
        RefreshParticleInspector();
    }

    private IEnumerable<CellEdit> BreakTargets(SceneBlockChunkTimeline editor, int depth)
    {
        var grid = MinecraftGridAtPlayhead(editor.Scene, editor.Grid);
        if (_minecraftSelection is { } area && depth == _minecraftSelectionDepth)
            return ReadMinecraftCells(grid, area, depth).Where(edit => edit.Material >= 0);
        if (_particleTarget is { } target && target.Editor == editor && target.Frame == _frame
            && target.Cell.Depth == depth && grid.Get(target.Cell) is var material && material >= 0)
            return [new(target.Cell, material)];
        return [];
    }

    private bool CanBreakBlocks()
    {
        if (_playing || _changingParticles || _minecraftBlockBrushCommit is not null
            || _minecraftChunkEditor is not { } editor || !IsScene2DFrontView()
            || !ReferenceEquals(ActiveScene(), editor.Scene) || (_particleTarget is null && !_minecraftSelection.HasValue))
            return false;
        var (layer, depth) = MinecraftActiveLayer(editor.Scene);
        if (layer is null || editor.IsDepthLocked(depth) || editor.IsDepthHidden(depth)
            || !IsMinecraftGridExposure(editor.Scene, layer.Id)) return false;
        var drawing = editor.Scene.DrawingScene;
        var index = Array.IndexOf(drawing.LayerIds, layer.Id);
        return index >= 0 && !drawing.IsLayerEffectivelyLocked(index) && drawing.IsLayerEffectivelyVisible(index)
            && BreakTargets(editor, depth).Any();
    }

    private void RefreshParticleInspector()
    {
        if (_changingParticles || _particles is not { IsDisposed: false } view) return;
        if (_particleTarget is { } t && (t.Editor != _minecraftChunkEditor || t.Frame != _frame
            || MinecraftActiveLayer(t.Editor.Scene).Depth != t.Cell.Depth))
        {
            _particleTarget = null;
            _stage.SetBlockSelection(null, default, -1);
        }
        var canBreak = CanBreakBlocks();
        if (_extensionInspectorPage is MinecraftSceneExtensionPanel blocks) blocks.CanBreak = canBreak;
        if (!view.Visible || _playing) return;
        var scene = IsSceneCompositionContext() ? ActiveScene() : null;
        var effects = scene?.Layers.Where(l => l.Particle is not null).Select(l => (l.Id, l.Name)).ToArray() ?? [];
        var selected = _particleLayerId is { } id ? scene?.FindLayer(id)?.Particle : null;
        if (selected is null) _particleLayerId = null;
        using var bitmap = selected?.TextureId is { } texture ? ParticleTexture(texture) : null;
        view.Bind(effects, _particleLayerId, selected?.Settings, bitmap, (float)_playbackSettings.Fps,
            canBreak, scene?.ParticleColliders.Length ?? 0);
    }

    private Bitmap? ParticleTexture(string? id, BlockGridMaterial? material = null, Cell cell = default)
    {
        if (id is null || ResolveBitmapImageRaster(id) is not { } raster) return null;
        if (material is not null)
            raster = BitmapImageRasterizer.ApplyObjectAppearance(raster, raster.Key with
            {
                BiomeTintArgb = material.BiomeTintArgb, BiomeTintGrassSide = material.BiomeTintGrassSide,
                LeafTextureVariant = BlockGridMaterial.LeafTextureVariant(material.Name, material.Occludes, cell)
            });
        using var lease = raster.AcquireBitmap();
        return (Bitmap)lease.Bitmap.Clone();
    }

    private void ParticleMessage(string message)
    {
        _particles?.Report(message);
        if (_minecraftChunkEditor is not null) ReportMinecraftDepthEdit(message);
    }

    private SceneDefinition? ParticleScene()
    {
        if (!_changingParticles && !_playing && _minecraftBlockBrushCommit is null && IsSceneCompositionContext()
            && ActiveScene() is { } scene && CommitTextEdit()) return scene;
        ParticleMessage(ParticleText("Pause playback and open a scene first.", "请暂停播放并打开场景。"));
        return null;
    }

    private void RequestBlockBreak()
    {
        var scene = ParticleScene();
        if (scene is null || _minecraftChunkEditor is not { } editor || !CanBreakBlocks())
        {
            ParticleMessage(ParticleText("Select an unlocked block in front view.", "请在正视图选中未锁定的方块。"));
            return;
        }
        var (host, depth) = MinecraftActiveLayer(scene);
        if (host is null || !CanEditMinecraftDepth(editor, depth)) return;
        var cells = BreakTargets(editor, depth).ToArray();
        var source = MinecraftGridAtPlayhead(scene, editor.Grid);
        var first = source.Palette[cells[0].Material];
        using var bitmap = ParticleTexture(first.AssetId, first, cells[0].Cell);
        if (bitmap is null) { ParticleMessage(MissingParticleTexture); return; }
        var start = _frame;
        using var dialog = new McBreakDialog(MinecraftBlockNames.DisplayName(first.Name), bitmap, start,
            (float)_playbackSettings.Fps, cells.Length);
        if (dialog.ShowDialog(this) != DialogResult.OK || _frame != start || editor != _minecraftChunkEditor
            || !CanBreakBlocks() || !BreakTargets(editor, depth).SequenceEqual(cells)) return;
        var settings = dialog.Settings with { Id = "block_break" };
        var last = (long)start + settings.Delay + (cells.Length - 1L) * settings.Stagger;
        var track = scene.Timeline.FindTrackByTargetId(host.Id);
        if (track is null || last + settings.Duration >= int.MaxValue
            || track.Keyframes.Any(k => k.Frame > start && k.Frame <= last)
            || track.Tweens.Any(t => t.StartFrame <= last && t.EndFrame > start))
        {
            ParticleMessage(ParticleText("A key or tween crosses the break time. Choose an earlier frame.",
                "破坏时间跨过了已有关键帧或补间，请缩短延迟或切换起始帧。"));
            return;
        }
        var next = track.Keyframes.FirstOrDefault(k => k.Frame > last);
        if (next.Frame > last && ModernMessageDialog.Show(this,
                string.Format(ParticleText("The existing key at frame {0} may restore blocks. Keep it and continue?",
                    "第 {0} 帧已有关键帧，届时方块可能重新出现。保留该帧并继续？"), next.Frame),
                UiLocalization.T("Add break particles"), MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        ChangeParticles(scene, added =>
        {
            // Keep the block projection and its lighting neighbours exposed up to the last scheduled edit.
            var oldDuration = scene.FrameCount;
            foreach (var id in editor.Grid.Layers.Values.Distinct())
                if (scene.Timeline.FindTrackByTargetId(id) is { } terrain && terrain.Duration <= last
                    && terrain.Duration == oldDuration && terrain.EvaluateExposure(start).HasContent)
                    scene.Timeline.SetTrackDuration(terrain.Id, (int)last + settings.Duration);
            if (track.Duration <= last)
                throw new InvalidOperationException(ParticleText("The block layer ends before the break.", "方块图层在破坏前已结束。"));
            var effects = new List<McParticleEffect>();
            for (var i = 0; i < cells.Length; i++)
            {
                var cell = cells[i].Cell;
                var material = source.Palette[cells[i].Material];
                using var texture = ParticleTexture(material.AssetId, material, cell)
                    ?? throw new InvalidDataException(MissingParticleTexture);
                var textureId = material.BiomeTintArgb is not null || BlockGridMaterial.LeafTextureVariant(material.Name, material.Occludes, cell) != 0
                    ? StorePixelArtwork(texture, added, UiLocalization.T("MC Particles")) : material.AssetId!;
                effects.Add(new(settings with { Seed = 1 + (settings.Seed - 1 + i) % 999999 },
                    start + i * settings.Stagger, source.ArtworkCenter(cell), source.CellSize, textureId, null, depth));
            }
            foreach (var group in cells.Select((edit, i) => (edit, frame: effects[i].StartFrame + settings.Delay)).GroupBy(x => x.frame))
            {
                var grid = editor.Grid.GridAtFrame(scene.Timeline, group.Key);
                var removals = group.Select(x => new CellEdit(x.edit.Cell, -1)).ToArray();
                MinecraftBlockEditing.ApplyKeyframedStroke(_project, scene, grid, group.Key, depth, removals);
            }
            foreach (var effect in effects) GenerateParticleLayer(scene, effect, host, null, added);
        });
    }

    private static string MissingParticleTexture => ParticleText("The source block texture is missing.", "缺少方块贴图，请先恢复素材。");

    private void AddParticles(McParticleSettings settings, bool bind)
    {
        if (settings.Id == "block_break") { RequestBlockBreak(); return; }
        if (ParticleScene() is not { } scene) return;
        var target = bind ? SelectedSceneInstance() : null;
        string? artworkLayerId = null;
        var origin = target?.EvaluatePosition(_frame) ?? _stage.ScreenToWorld(new Point(_stage.ClientSize.Width / 2, _stage.ClientSize.Height / 2));
        if (bind && target is null && IsSceneDrawingContext() && SelectedActiveDrawingObjectIndices() is [var item])
        {
            var layerId = _scene.LayerIds[_scene.ObjectLayer[item]];
            if (scene.FindLayer(layerId) is { Particle: null } && scene.BlockGrid?.Layers.Values.Contains(layerId) != true
                && _scene.GetCelObjectIndices(_scene.ObjectLayer[item], _scene.ObjectKeyframeFrame[item]).Count == 1)
            {
                artworkLayerId = layerId;
                var b = _scene.GetObjectWorldBounds(item);
                origin = new(b.Left + b.Width / 2, b.Top + b.Height / 2);
            }
        }
        if (bind && artworkLayerId is null && (target is null || !scene.Instances.Contains(target)))
        {
            ParticleMessage(ParticleText("Select an instance or one object on its own layer.", "请选择实例或独立图层中的单个图稿。"));
            return;
        }
        var host = (target?.SceneLayerId ?? artworkLayerId) is { } hostId ? scene.FindLayer(hostId) : null;
        var effect = new McParticleEffect(settings, _frame, origin, scene.BlockGrid?.CellSize ?? VectorUnits.FromPixels(160),
            null, target?.Id, -1) { ArtworkLayerId = artworkLayerId };
        ChangeParticles(scene, added => GenerateParticleLayer(scene, effect, host, null, added));
    }

    private void SetParticleColliders(bool clear)
    {
        if (ParticleScene() is not { } scene) return;
        var boxes = new List<RectangleF>();
        if (!clear)
        {
            if (ReferenceEquals(_scene, scene.DrawingScene))
                boxes.AddRange(SelectedActiveDrawingObjectIndices().Select(i => SmartObjectBounds(_scene, i)));
            var instanceBounds = SmartInstanceBounds();
            foreach (var instance in SelectedSceneInstances())
                if (instanceBounds.TryGetValue(instance.Id, out var bounds)) boxes.Add(bounds);
            if (boxes.Count == 0 || !boxes.All(McParticleEffect.ValidCollider))
            {
                ParticleMessage(ParticleText("Select a shape or instance first.", "请先选择图形或实例。"));
                return;
            }
        }
        RectangleF[] next = clear ? [] : scene.ParticleColliders.Concat(boxes).Distinct().ToArray();
        if (next.Length > McParticleEffect.MaxColliders)
        {
            ParticleMessage(ParticleText("Too many collision boxes.", "碰撞框数量超出上限。"));
            return;
        }
        if (!scene.ParticleColliders.SequenceEqual(next))
            ChangeParticles(scene, _ => scene.ParticleColliders = next);
    }
}
