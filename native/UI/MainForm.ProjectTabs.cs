namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private sealed record ProjectTabSession(EditorRestartState State)
    {
        public ProjectTabHistory? History { get; init; }
        public TimelineSelectionSnapshot? TimelineSelection { get; init; }
        public string? TimelineGroupId { get; init; }
        public KeyValuePair<string, SceneDimension>[] ViewDimensions { get; init; } = [];
    }

    private sealed record ProjectTabHistory(
        DrawingUndoEntry[] Drawing,
        SceneTimelineUndoEntry[] Timeline,
        CanvasSettingsUndo[] Canvas,
        CanvasSettingsUndo[] CanvasRedo,
        SharedAssetUndoEntry[] Assets,
        SymbolDeletionHistory[] Symbols,
        PanelCommandHistory[] Panels,
        DocumentRedoEntry[] Redo,
        KeyValuePair<SceneDefinition, ScenePanelHistory>[] ScenePanels);

    // The active tab is bound directly to the workbench. Its slot is null until parked.
    private readonly List<ProjectTabSession?> _projectTabs = [null];
    private int _activeProjectTabIndex;

    private ProjectTabCaption ActiveProjectCaption => new(_project.Name,
        string.IsNullOrEmpty(_projectPackagePath) ? _projectManifestPath : _projectPackagePath, _projectDirty);

    private void RefreshProjectTabs()
    {
        var tabs = _projectTabs.Select(tab => tab is null ? ActiveProjectCaption : new ProjectTabCaption(
            tab.State.Project.Name,
            string.IsNullOrEmpty(tab.State.ProjectPackagePath) ? tab.State.ProjectManifestPath : tab.State.ProjectPackagePath,
            tab.State.ProjectDirty)).ToArray();
        _projectTabStrip.SetTabs(tabs, _activeProjectTabIndex);
        RefreshFlashImportReport();
    }

    private void FinishProjectTabInteraction()
    {
        StopPlayback();
        CompleteInspectorGeometryEdit();
        CompleteAnchorEdit();
        CompleteSceneOpticsEdit();
        CompleteMaterialContinuousEdit();
        CompleteFillEdgeBezierSessionForContextChange();
        FinishPointerInteractionForContextChange();
        if (IsSymbolEditing) ExitSceneSymbolEditing();
        CloseNativeExtensionChunk(restoreTimeline: true);
        CancelRandomFracturePreview();
    }

    private void ParkActiveProjectTab()
    {
        FinishProjectTabInteraction();
        _projectTabs[_activeProjectTabIndex] = new(CaptureActiveProjectState())
        {
            History = new(_undoStack.ToArray(), _sceneTimelineUndoStack.ToArray(),
                _canvasSettingsUndo.ToArray(), _canvasSettingsRedo.ToArray(), _sharedAssetUndoStack.ToArray(),
                _symbolDeletionUndo.ToArray(), _panelCommandUndo.ToArray(), _documentRedo.ToArray(),
                _scenePanelHistories.ToArray()),
            TimelineSelection = _timeline.CaptureSelectionSnapshot(),
            TimelineGroupId = _timeline.BoundTimeline.ActiveTabGroupId,
            ViewDimensions = _sceneViewDimensions.ToArray()
        };
    }

    private void AddProjectTab()
    {
        ParkActiveProjectTab();
        _activeProjectTabIndex = _projectTabs.Count;
        _projectTabs.Add(null);
        _sceneViewDimensions.Clear();
    }

    private void SelectProjectTab(int index)
    {
        if (index == _activeProjectTabIndex || index < 0 || index >= _projectTabs.Count || !CommitTextEdit()) return;
        ParkActiveProjectTab();
        ActivateProjectTab(index);
    }

    private void ActivateProjectTab(int index)
    {
        var tab = _projectTabs[index]!;
        _activeProjectTabIndex = index;
        _projectTabs[index] = null;
        _sceneViewDimensions.Clear();
        foreach (var (sceneId, dimension) in tab.ViewDimensions) _sceneViewDimensions.Add(sceneId, dimension);

        RestoreRestartState(tab.State);
        if (tab.TimelineGroupId is { } groupId) _timeline.BoundTimeline.SetActiveTabGroup(groupId);
        if (tab.TimelineSelection is { } selection) _timeline.RestoreSelectionSnapshot(selection);
        _stage.RestoreViewState(tab.State.StageView);
        if (tab.History is { } history)
        {
            RestoreStack(_undoStack, history.Drawing);
            RestoreStack(_sceneTimelineUndoStack, history.Timeline);
            RestoreStack(_canvasSettingsUndo, history.Canvas);
            RestoreStack(_canvasSettingsRedo, history.CanvasRedo);
            RestoreStack(_sharedAssetUndoStack, history.Assets);
            RestoreStack(_symbolDeletionUndo, history.Symbols);
            RestoreStack(_panelCommandUndo, history.Panels);
            RestoreStack(_documentRedo, history.Redo);
            foreach (var (scene, saved) in history.ScenePanels) _scenePanelHistories[scene] = saved;
        }
        UpdateStatusBar();

        static void RestoreStack<T>(Stack<T> stack, T[] entries)
        {
            stack.Clear();
            for (var entry = entries.Length - 1; entry >= 0; entry--) stack.Push(entries[entry]);
        }
    }

    private void CloseProjectTab(int index)
    {
        if (index < 0 || index >= _projectTabs.Count) return;
        var previousIndex = _activeProjectTabIndex;
        if (index != _activeProjectTabIndex && _projectTabs[index]?.State.ProjectDirty == true)
        {
            SelectProjectTab(index);
            if (index != _activeProjectTabIndex) return;
        }
        if (index != _activeProjectTabIndex)
        {
            _projectTabs.RemoveAt(index);
            if (index < _activeProjectTabIndex) _activeProjectTabIndex--;
            RefreshProjectTabs();
            return;
        }

        if (!CommitTextEdit()) return;
        FinishProjectTabInteraction();
        if (!TryContinueAfterUnsavedChanges())
        {
            SelectProjectTab(previousIndex);
            return;
        }
        if (_projectTabs.Count == 1)
        {
            CreateNewProject();
            return;
        }

        _projectTabs.RemoveAt(index);
        var neighbor = previousIndex == index ? Math.Min(index, _projectTabs.Count - 1)
            : previousIndex - (previousIndex > index ? 1 : 0);
        ActivateProjectTab(neighbor);
    }

    private bool TryCloseAllProjectTabs()
    {
        if (!TryContinueAfterUnsavedChanges()) return false;
        var originalIndex = _activeProjectTabIndex;
        for (var index = 0; index < _projectTabs.Count; index++)
        {
            if (index == originalIndex || _projectTabs[index]?.State.ProjectDirty != true) continue;
            SelectProjectTab(index);
            if (index == _activeProjectTabIndex && TryContinueAfterUnsavedChanges()) continue;
            SelectProjectTab(originalIndex);
            return false;
        }
        SelectProjectTab(originalIndex);
        return true;
    }

    private int FindOpenProjectTab(string fullPath, bool includeActive)
    {
        for (var index = 0; index < _projectTabs.Count; index++)
        {
            var state = _projectTabs[index]?.State;
            if (state is null && !includeActive) continue;
            if (SamePath(fullPath, state?.ProjectManifestPath ?? _projectManifestPath)
                || SamePath(fullPath, state?.ProjectPackagePath ?? _projectPackagePath)) return index;
        }
        return -1;

        static bool SamePath(string fullPath, string path) => !string.IsNullOrEmpty(path)
            && string.Equals(fullPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
    }

    private void EnsureProjectDestinationAvailable(string path)
    {
        if (FindOpenProjectTab(Path.GetFullPath(path), includeActive: false) >= 0)
            throw new IOException(UiLocalization.T("This file belongs to another open project tab."));
    }

    private void RestoreProjectTabs(EditorRestartState state)
    {
        _projectTabs.Clear();
        _projectTabs.AddRange(state.InactiveProjects.Select(project => new ProjectTabSession(project)));
        _activeProjectTabIndex = Math.Clamp(state.ActiveProjectIndex, 0, _projectTabs.Count);
        _projectTabs.Insert(_activeProjectTabIndex, null);
        RestoreRestartState(state);
    }
}
