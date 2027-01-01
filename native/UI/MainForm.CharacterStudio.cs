using System.Runtime.CompilerServices;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private CharacterStudio? _characterStudio;
    private readonly ConditionalWeakTable<VectorProject, Dictionary<string, CharacterProfile>> _characterSources = new();
    private (VectorProject Project, string? Instance, string? Marker, int Frame)? _characterSelection;
    private InstanceAppearanceEditSession? _characterEdit;

    private void ShowCharacterStudio()
    {
        if (!_inspectorPanelOpen) ToggleInspectorPanel();
        RevealInspectorCategory(InspectorCategory.Characters, "Character Studio");
    }

    private CharacterStudio CreateCharacterStudio()
    {
        var studio = new CharacterStudio(() => _project, SelectedCharacterParts);
        _characterStudio = studio;
        studio.BrowseAssets += () =>
        {
            if (!_vaultDrawerOpen) ToggleVaultDrawer();
            _libraryVaultPanel.ShowCharacterAssets();
        };
        studio.Saved += profile => _characterSources.GetOrCreateValue(_project)[profile.Id] = profile;
        studio.Removed += id => _characterSources.GetOrCreateValue(_project).Remove(id);
        studio.Place += item => InsertCharacter(item, null);
        studio.EditStarted += item =>
        {
            if (_instanceAppearanceEditSession is not null || _playing ||
                SelectedCharacter()?.Detail != CharacterStudio.Marker(item.CharacterId, item.Part)) return;
            BeginInstanceAppearanceEdit();
            _characterEdit = _instanceAppearanceEditSession;
        };
        studio.EditEnded += cancel =>
        {
            var session = _characterEdit;
            _characterEdit = null;
            if (session is null || session != _instanceAppearanceEditSession) return;
            if (cancel) CancelInstanceAppearanceEdit();
            else CompleteInstanceAppearanceEdit();
        };
        studio.FramePicked += item =>
        {
            if (_playing || SelectedCharacter() is not { } target ||
                target.Detail != CharacterStudio.Marker(item.CharacterId, item.Part) ||
                (uint)item.Frame >= target.FrameCount || _characterEdit != _instanceAppearanceEditSession) return;
            ApplyDrawingObjectPlaybackSettings(new(_project.PlaybackFps, DrawingObjectPlaybackMode.HoldFrame,
                item.Frame, DrawingObjectPlaybackChangedFields.Mode | DrawingObjectPlaybackChangedFields.HoldFrame));
        };
        studio.VisibleChanged += (_, _) =>
        {
            _characterSelection = null;
            if (studio.Visible) SyncCharacterSelection();
        };
        return studio;
    }

    private DrawingObjectDefinition? SelectedCharacter()
    {
        if (_selectedSceneInstanceIds.Count != 1 || _selectedObjects.Count > 0 ||
            SelectedSceneInstance() is not { } instance) return null;
        var definition = FindVaultSymbol(instance.DrawingObjectId);
        return definition?.Detail.StartsWith("Character Studio/", StringComparison.Ordinal) == true ? definition : null;
    }

    private void SyncCharacterSelection()
    {
        if (_characterStudio is not { Visible: true, IsDisposed: false } studio || _playing) return;
        var target = SelectedCharacter();
        var instance = target is null ? null : SelectedSceneInstance();
        var state = (_project, instance?.Id, target?.Detail, instance?.EvaluateState(_frame).HoldFrame ?? 0);
        if (_characterSelection == state && !studio.Adding) return;
        _characterSelection = state;
        studio.FollowSelection(state.Item3, state.Item4);
    }

    private CharacterLayer[] SelectedCharacterParts()
    {
        var selected = SelectedSceneInstances();
        if (selected.Count == 0) return [];
        var scene = IsSceneCompositionContext() ? ActiveScene()?.DrawingScene : ActiveDrawingObject()?.Scene;
        if (scene is null) return [];
        var bounds = SmartInstanceBounds();
        var layers = scene.LayerIds.Select((id, i) => (id, i)).ToDictionary(pair => pair.id, pair => pair.i);
        var result = new List<CharacterLayer>();
        foreach (var item in selected.OrderBy(item => layers.GetValueOrDefault(item.SceneLayerId, int.MaxValue)))
        {
            if (FindVaultSymbol(item.DrawingObjectId) is not { IsOpenCanvas: false } symbol) continue;
            var state = item.EvaluateState(_frame);
            if (!state.Visible) continue;
            var local = DrawingObjectInstanceDefinition.ResolvePlaybackFrame(_frame, _project.PlaybackFps, symbol.FrameCount, state);
            var rect = bounds.GetValueOrDefault(item.Id, new RectangleF(state.Position, SizeF.Empty));
            result.Add(new(symbol.Id, symbol.Name, local, state, rect, result.Count, item.OpticalMaterialOverride));
        }
        return result.ToArray();
    }

    private bool TryDragSelectedCharacterParts()
    {
        if (_characterStudio is not { AcceptsSelection: true, Visible: true } || _selectedSceneInstanceIds.Count == 0) return false;
        var placements = SelectedCharacterParts();
        if (placements.Length == 0) return false;
        _stage.DoDragDrop(new CharacterSelectionDrag(_project.Id, [], Placements: placements), DragDropEffects.Copy);
        return true;
    }

    private bool CanInsertCharacter()
    {
        if (_playing || IsShotDirectorContext() || IsSceneMaskEditing() || _timeline.Context is SceneBlockChunkTimeline)
            return false;
        var scene = IsSceneCompositionContext() ? ActiveScene()?.DrawingScene : ActiveDrawingObject()?.Scene;
        return scene is not null && (uint)scene.ActiveLayer < scene.LayerCount
            && scene.GetLayerKind(scene.ActiveLayer) != DrawingLayerKind.Folder
            && !scene.IsLayerEffectivelyLocked(scene.ActiveLayer);
    }

    private bool InsertCharacter(CharacterPlacement item, PointF? position)
    {
        if (!CanInsertCharacter() || !CommitTextEdit())
        {
            ModernMessageDialog.Show(this, PluginUi.Text("Select an editable layer and stop playback first.",
                "请先停止播放并选择可编辑的内容图层。"), PluginUi.Text("Character Studio", "角色工作台"));
            return false;
        }
        var marker = CharacterStudio.Marker(item.CharacterId, item.Part);
        var symbol = _project.DrawingObjects.FirstOrDefault(d => d.Detail == marker && CanPlaceDroppedDrawingObject(d));
        VectorProject.LibraryHistoryState? before = null;
        try
        {
            if (symbol is null)
            {
                before = _project.CaptureLibraryHistory();
                var profiles = _characterSources.GetOrCreateValue(_project);
                if (!profiles.TryGetValue(item.CharacterId, out var profile)
                    || profile.Parts.SelectMany(p => p.Frames).Any(f => FindVaultSymbol(f.SymbolId) is null))
                    profile = CharacterLibraryStore.Import(_project, item.CharacterId);
                symbol = CharacterRigBuilder.Build(_project, profile, item.Part);
                symbol.Name = item.Part < 0 ? profile.Name : $"{profile.Name} · {profile.Parts[item.Part].Name}";
                symbol.Detail = marker;
                profiles[profile.Id] = profile;
            }
            if ((uint)item.Frame >= symbol.FrameCount ||
                !PlaceLibraryAssets(new(_project.Id, [symbol.Id], [], []), position, item.Frame))
            {
                if (before is not null) _project.RestoreLibraryHistory(before);
                return false;
            }
            before = null;
            _libraryVaultPanel.RefreshProjectObjects();
            MarkProjectDirty();
            return true;
        }
        catch (Exception error)
        {
            if (before is not null) _project.RestoreLibraryHistory(before);
            AppLog.Error("Character placement", error);
            ShowProjectFileError(PluginUi.Text("Unable to place character.", "无法放置角色。"), error);
            return false;
        }
    }
}
