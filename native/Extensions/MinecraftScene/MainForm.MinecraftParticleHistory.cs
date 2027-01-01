namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private sealed record ParticleState(SceneLayerSnapshot Layers, AnimationTimelineSnapshot Timeline,
        SceneShotSnapshot[] Shots, string? Selected);

    private void ChangeParticles(SceneDefinition scene, Action<List<string>> change)
    {
        if (_changingParticles || !ReferenceEquals(ActiveScene(), scene)) return;
        var project = _project;
        ParticleState Capture() => new(scene.CreateLayerSnapshot(), scene.Timeline.CreateSnapshot(),
            scene.CreateShotSnapshot(), _particleLayerId);
        var before = Capture();
        var added = new List<string>();
        _changingParticles = true;
        string? failure = null;
        try
        {
            using (scene.Timeline.BeginBatchUpdate())
            {
                change(added);
                scene.SynchronizeTimelineTracks();
            }
            var after = Capture();
            var images = added.Select(id => project.FindImageAsset(id)!).ToArray();
            PushPanelHistory(new(project, () => Restore(before, false), () => Restore(after, true)));

            void Restore(ParticleState state, bool redo)
            {
                _changingParticles = true;
                try
                {
                    if (redo)
                    {
                        var restoredIds = new List<string>();
                        try
                        {
                            foreach (var asset in images)
                            {
                                if (!project.TryAddImageAsset(asset.Id, asset.Name, asset.SourcePath, asset.ProjectRelativePath,
                                        asset.Sha256, asset.PixelWidth, asset.PixelHeight, asset.NaturalPixelsPerUnit,
                                        asset.ImportSettings, out var restored) || restored is null)
                                    throw new InvalidOperationException(MissingParticleTexture);
                                restored.OriginalSourcePath = "";
                                restoredIds.Add(asset.Id);
                            }
                        }
                        catch
                        {
                            foreach (var id in restoredIds) project.TryRemoveImageAsset(id, out _);
                            throw;
                        }
                    }
                    ApplyState(state);
                    if (!redo) foreach (var id in added) project.TryRemoveImageAsset(id, out _);
                }
                finally { _changingParticles = false; }
                RefreshParticleChange(scene);
            }
        }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException
            or IOException or UnauthorizedAccessException or OverflowException or System.Runtime.InteropServices.ExternalException)
        {
            ApplyState(before);
            foreach (var id in added) project.TryRemoveImageAsset(id, out _);
            failure = error.Message;
        }
        finally { _changingParticles = false; }

        if (failure is not null)
        {
            _minecraftFrameGrid = null;
            RefreshParticleInspector();
            ParticleMessage(failure);
            return;
        }
        RefreshParticleChange(scene);

        void ApplyState(ParticleState state)
        {
            using var batch = scene.Timeline.BeginBatchUpdate();
            scene.RestoreLayerSnapshot(state.Layers);
            scene.RestoreShotSnapshot(state.Shots);
            scene.Timeline.RestoreSnapshot(state.Timeline);
            if (ReferenceEquals(ActiveScene(), scene)) _particleLayerId = state.Selected;
        }
    }

    private void RefreshParticleChange(SceneDefinition scene)
    {
        _minecraftFrameGrid = null;
        MarkProjectDirty();
        _libraryVaultPanel.RefreshProjectObjects();
        if (!ReferenceEquals(ActiveScene(), scene) || !IsSceneCompositionContext()) return;
        if (_minecraftChunkEditor is not null)
        {
            _minecraftChunkChanged = true;
            ClearNativeExtensionSelection();
        }
        ClearSelection();
        scene.DrawingScene.EditFrame = _frame;
        _timeline.RefreshTimeline();
        SyncTimelineFrameRange();
        _hierarchyPanel.RefreshScene();
        RebuildSceneComposition();
        UpdateInspector();
        RefreshParticleInspector();
        _stage.Invalidate();
    }

    private void EditParticles(McParticleSettings? settings, bool delete)
    {
        if (ParticleScene() is not { } scene || _particleLayerId is not { } id
            || scene.FindLayer(id) is not { Particle: { } source } layer) return;
        var drawing = scene.DrawingScene;
        var index = Array.IndexOf(drawing.LayerIds, id);
        if (index < 0 || drawing.IsLayerEffectivelyLocked(index))
        {
            ParticleMessage(ParticleText("Unlock the particle layer first.", "请先解锁粒子图层。"));
            return;
        }
        if (settings is null && !delete)
        {
            // Generated sprites already occupy ordinary editable Cels. Detach just their recipe.
            ChangeParticles(scene, _ => { layer.Particle = null; _particleLayerId = null; });
            return;
        }
        if (scene.InstancesInLayer(id).Count > 0 || layer.MaskLayerId.Length != 0
            || source.ContentStamp != McParticleFrames.Stamp(scene, layer))
        {
            ParticleMessage(ParticleText("This layer has manual edits. Convert it to frames to keep those edits.",
                "图层已有手动修改。请转换为逐帧动画以保留这些修改。"));
            return;
        }
        if (delete && ModernMessageDialog.Show(this, ParticleText("Delete this particle layer? Block edits will remain.",
                "删除这个粒子图层？已执行的方块破坏会保留。"), UiLocalization.T("MC Particles"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        ChangeParticles(scene, added =>
        {
            if (delete)
            {
                if (!_project.TryRemoveSceneLayers(scene.Id, [id]))
                    throw new InvalidOperationException(ParticleText("Cannot remove the last layer.", "不能删除最后一个图层。"));
                _particleLayerId = null;
                return;
            }
            var updated = settings! with { Id = source.Settings.Id };
            if (updated.Id == "block_break")
                updated = updated with { Delay = source.Settings.Delay, Stagger = source.Settings.Stagger };
            GenerateParticleLayer(scene, source with { Settings = updated }, null, layer, added);
        });
    }

    private void GenerateParticleLayer(SceneDefinition scene, McParticleEffect effect,
        SceneLayerDefinition? host, SceneLayerDefinition? layer, List<string> added)
    {
        if (!effect.IsValid() || !McParticleCatalog.Contains(effect.Settings.Id))
            throw new InvalidOperationException(ParticleText("Invalid particle parameters.", "粒子参数无效。"));
        using var bitmap = effect.TextureId is { } id ? ParticleTexture(id) : null;
        if (effect.Settings.Id == "block_break" && bitmap is null) throw new InvalidDataException(MissingParticleTexture);
        if (layer is null)
        {
            var item = McParticleCatalog.Items.First(i => i.Id == effect.Settings.Id);
            var label = ParticleText(item.Id.Replace('_', ' '), item.Label);
            var name = $"{label} · {effect.StartFrame + effect.Settings.Delay}";
            var position = host is null ? 0 : Array.IndexOf(scene.DrawingScene.LayerIds, host.Id);
            var active = scene.ActiveLayerId;
            if (!_project.TryAddSceneLayer(scene.Id, name, out layer) || layer is null)
                throw new InvalidOperationException(ParticleText("Cannot add a particle layer.", "无法添加粒子图层。"));
            if (position >= 0 && position != scene.Layers.Count - 1 && !_project.TryMoveSceneLayer(scene.Id, layer.Id, position))
                throw new InvalidOperationException(ParticleText("Cannot place this layer.", "无法放置此图层。"));
            if (host is not null) scene.SetLayerParallax(layer.Id, host.ParallaxDepth, host.ParallaxEnabled);
            if (_minecraftChunkEditor is not null) scene.SetActiveLayer(active);
        }
        var textureName = UiLocalization.T("MC Particles");
        McParticleFrames.Write(scene, layer, effect, bitmap, (float)_playbackSettings.Fps,
            image => StorePixelArtwork(image, added, textureName));
        _particleLayerId = layer.Id;
    }
}
