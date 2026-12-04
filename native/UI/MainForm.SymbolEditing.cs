using System.Numerics;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private sealed record SymbolEditingSession(string SceneId, string InstanceId, string SymbolId,
        int SceneFrame, string? PreviousSymbolId, StageViewState SceneView,
        Bitmap Reference, Matrix3x2 ReferencePixelsToLocal, SymbolEditingSession? Parent);

    private SymbolEditingSession? _symbolEditingSession;
    private bool _updatingWorkspaceHeader;
    private bool _workspaceHeaderLayoutQueued;
    private bool _inlineDrawingObjectNameAllowed = true;
    private int _drawingObjectNameNaturalWidth;
    private Rectangle _lastWorkbenchActionsBounds;
    private Button? _symbolEditingReturnButton;
    private readonly List<Button> _symbolEditingPathButtons = [];
    private bool IsSymbolEditing => _symbolEditingSession is not null;
    private SceneBlockChunkTimeline? ActiveBlockChunkBreadcrumb =>
        _stage.BlockChunkEditing ? _timeline.Context as SceneBlockChunkTimeline : null;
    private bool IsDrawingWorkspaceContext => IsSymbolEditing
        || _workspaceTabs.SelectedView == WorkspaceView.BasicDrawing;
    private WorkspaceView EditingWorkspace => IsSymbolEditing
        ? WorkspaceView.BasicDrawing : _workspaceTabs.SelectedView;

    private bool BeginSceneSymbolEditing(SceneCompositionObjectOwner owner)
    {
        if ((!IsSymbolEditing && (!IsSceneCompositionContext() || !IsScene2DFrontView()))
            || !CommitTextEdit()) return false;
        var scene = ActiveScene();
        var parent = _symbolEditingSession;
        var instances = parent is null ? scene?.Instances : ActiveDrawingObject()?.Instances;
        var instance = instances?.FirstOrDefault(candidate => candidate.Id == owner.RootInstanceId
            || candidate.Id == owner.InstanceId);
        var symbol = _drawingObjects.FirstOrDefault(candidate => candidate.Id == instance?.DrawingObjectId);
        if (scene is null || instance is null || symbol is null) return false;
        for (var ancestor = parent; ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor.SymbolId == symbol.Id) return false;
        var state = instance.EvaluateState(_frame);
        // A warped or spatial placement needs its existing independent symbol editor.
        if (state.Distortion is not null || state.RotationX != 0 || state.RotationY != 0) return false;
        var transform = Matrix3x2.CreateTranslation(-symbol.Anchor.X, -symbol.Anchor.Y)
            * DrawingObjectInstanceDefinition.CreatePlanarTransform(state);
        Matrix3x2 sceneToScreen;
        if (_stage.RendersReferenceProjection)
        {
            if (!_stage.TryProjectScenePosition(Vector3.Zero, out var origin, out _)
                || !_stage.TryProjectScenePosition(new Vector3(1024, 0, 0), out var axisX, out _)
                || !_stage.TryProjectScenePosition(new Vector3(0, 1024, 0), out var axisY, out _)) return false;
            sceneToScreen = new((axisX.X - origin.X) / 1024, (axisX.Y - origin.Y) / 1024,
                (axisY.X - origin.X) / 1024, (axisY.Y - origin.Y) / 1024, origin.X, origin.Y);
        }
        else
        {
            var origin = _stage.WorldToScreen(0, 0);
            var scale = VectorUnits.ToPixels(1) * _stage.Zoom;
            sceneToScreen = new(scale, 0, 0, scale, origin.X, origin.Y);
        }
        var localToScreen = transform * sceneToScreen;
        if (!Matrix3x2.Invert(localToScreen, out var screenToLocal)) return false;
        StopPlayback();
        FinishPointerInteractionForContextChange();
        var rootId = instance.Id;
        var image = _stage.CaptureSymbolEditingReference(rootId,
            parent is null ? null : _drawingObjectUnderlayResult);
        var sceneView = _stage.CaptureViewState();
        var sceneFrame = _frame;
        var parentFps = _playbackSettings.Fps;
        _symbolEditingSession = new(scene.Id, rootId, symbol.Id, sceneFrame,
            ActiveDrawingObject()?.Id, sceneView, image, screenToLocal, parent);
        _activeDrawingObjectIndex = _drawingObjects.ToList().IndexOf(symbol);
        ShowWorkspace(WorkspaceView.SceneEditor);
        SetFrame(instance.ResolvePlaybackFrame(sceneFrame, parentFps, symbol.FrameCount));
        var center = Vector2.Transform(new Vector2(_stage.Width / 2f, _stage.Height / 2f), screenToLocal);
        var zoom = MathF.Sqrt(MathF.Abs(localToScreen.GetDeterminant())) / VectorUnits.ToPixels(1);
        _stage.RestoreViewState(sceneView with { CameraX = center.X, CameraY = center.Y, Zoom = zoom });
        ApplySymbolEditingReference();
        BuildDrawingObjectTabs();
        _drawingObjectTabs.ScrollControlIntoView(_symbolEditingPathButtons.Last(button => button.Visible));
        ActivateTool(ToolMode.Select);
        _stage.Focus();
        return true;
    }

    private void ApplySymbolEditingReference()
    {
        if (_symbolEditingSession is { } session)
            _stage.SetSymbolEditingReference(session.Reference, session.ReferencePixelsToLocal);
    }

    private bool ExitSceneSymbolEditing()
    {
        if (_symbolEditingSession is not { } session) return false;
        while (session.Parent is { } parent) session = parent;
        return ReturnFromSymbolEditing(session);
    }

    private bool ExitParentSymbolEditing()
    {
        return _symbolEditingSession is { } session && ReturnFromSymbolEditing(session);
    }

    private bool ReturnFromSymbolEditing(SymbolEditingSession session)
    {
        var ancestor = _symbolEditingSession;
        while (ancestor is not null && !ReferenceEquals(ancestor, session)) ancestor = ancestor.Parent;
        if (ancestor is null) return false;
        if (!CommitTextEdit()) return false;
        StopPlayback();
        FinishPointerInteractionForContextChange();
        // Detach the bitmap from both renderers before disposing any exited levels.
        _stage.SetSymbolEditingReference(null);
        while (_symbolEditingSession is { } current && !ReferenceEquals(current, session.Parent))
        {
            _symbolEditingSession = current.Parent;
            current.Reference.Dispose();
        }
        var sceneIndex = _scenes.ToList().FindIndex(scene => scene.Id == session.SceneId);
        if (sceneIndex >= 0) _activeSceneIndex = sceneIndex;
        var previousIndex = _drawingObjects.ToList().FindIndex(symbol => symbol.Id == session.PreviousSymbolId);
        _activeDrawingObjectIndex = Math.Max(0, previousIndex);
        _frame = session.SceneFrame;
        InvalidateSceneCompositionCache();
        ShowWorkspace(WorkspaceView.SceneEditor);
        _stage.RestoreViewState(session.SceneView);
        BuildDrawingObjectTabs();
        if (IsSymbolEditing)
            _drawingObjectTabs.ScrollControlIntoView(_symbolEditingPathButtons.Last(button => button.Visible));
        var instances = IsSymbolEditing ? ActiveDrawingObject()?.Instances : ActiveScene()?.Instances;
        var instance = instances?.FirstOrDefault(candidate => candidate.Id == session.InstanceId);
        if (instance is not null) SetSceneInstanceSelection([instance], instance);
        _stage.Focus();
        return true;
    }

    private void ClearSymbolEditingSession()
    {
        _stage.SetSymbolEditingReference(null);
        while (_symbolEditingSession is { } session)
        {
            _symbolEditingSession = session.Parent;
            session.Reference.Dispose();
        }
        UpdateSymbolEditingBreadcrumb();
    }

    private void UpdateSymbolEditingBreadcrumb()
    {
        var chunk = ActiveBlockChunkBreadcrumb;
        var inContext = IsSymbolEditing || chunk is not null;
        if (inContext)
        {
            if (_symbolEditingReturnButton is null)
            {
                _symbolEditingReturnButton = new Button
                {
                    AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Height = ScaleDrawingObjectTabMetric(28),
                    UseMnemonic = false,
                    Margin = new Padding(0, 0, ScaleDrawingObjectTabMetric(4), 0)
                };
                Theme.StyleButton(_symbolEditingReturnButton);
                _symbolEditingReturnButton.Click += (_, _) =>
                {
                    if (ActiveBlockChunkBreadcrumb is not null) CloseNativeExtensionChunk(restoreTimeline: true);
                    else ExitSceneSymbolEditing();
                };
                _drawingObjectTabs.Controls.Add(_symbolEditingReturnButton);
            }
            var path = new List<SymbolEditingSession>();
            for (var session = _symbolEditingSession; session is not null; session = session.Parent)
                path.Add(session);
            path.Reverse();
            var sceneName = chunk?.Scene.Name ?? _scenes.FirstOrDefault(scene => scene.Id == path[0].SceneId)?.Name
                ?? UiLocalization.T("Scene");
            _symbolEditingReturnButton.Text = chunk is null ? sceneName : UiLocalization.T("Back to scene");
            _symbolEditingReturnButton.AccessibleName = $"{UiLocalization.T("Back to scene")}: {sceneName}";
            _symbolEditingReturnButton.Visible = true;
            _drawingObjectTabs.Controls.SetChildIndex(_symbolEditingReturnButton, 0);
            var pathLength = chunk is null ? path.Count : 1;
            for (var index = 0; index < pathLength; index++)
            {
                if (index == _symbolEditingPathButtons.Count)
                {
                    var button = new Button
                    {
                        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                        Height = ScaleDrawingObjectTabMetric(28),
                        UseMnemonic = false,
                        Margin = new Padding(0, 0, ScaleDrawingObjectTabMetric(4), 0)
                    };
                    Theme.StyleButton(button);
                    button.Click += (_, _) =>
                    {
                        if (button.Tag is SymbolEditingSession target) ReturnFromSymbolEditing(target);
                    };
                    _symbolEditingPathButtons.Add(button);
                    _drawingObjectTabs.Controls.Add(button);
                }
                var segment = _symbolEditingPathButtons[index];
                var name = chunk is null
                    ? _drawingObjects.FirstOrDefault(symbol => symbol.Id == path[index].SymbolId)?.Name ?? "?"
                    : chunk.Grid.SectionDepth > 0
                        ? $"{UiLocalization.T("MC Chunk")} ({chunk.Chunk.X}, {chunk.Chunk.Y}, {chunk.Chunk.Z})"
                        : $"{UiLocalization.T("MC Chunk")} ({chunk.Chunk.X}, {chunk.Chunk.Y})";
                UiLocalization.SetDataText(segment, $"› {name}");
                segment.AccessibleName = name;
                segment.Tag = index + 1 < path.Count ? path[index + 1] : null;
                if (index + 1 == pathLength) Theme.StyleActiveButton(segment);
                else Theme.StyleButton(segment);
                segment.Visible = true;
                _drawingObjectTabs.Controls.SetChildIndex(segment, index + 1);
            }
            for (var index = pathLength; index < _symbolEditingPathButtons.Count; index++)
            {
                _symbolEditingPathButtons[index].Visible = false;
                _symbolEditingPathButtons[index].Tag = null;
            }
        }
        else
        {
            if (_symbolEditingReturnButton is not null) _symbolEditingReturnButton.Visible = false;
            foreach (var button in _symbolEditingPathButtons)
            {
                button.Visible = false;
                button.Tag = null;
            }
        }
        // Reserve a scrollbar row so arbitrarily long paths retain every ancestor name.
        _drawingObjectTabs.AutoScroll = inContext;
        _drawingObjectRow.Visible = _workspaceTabs.SelectedView == WorkspaceView.BasicDrawing || inContext;
        if (_activeDrawingObjectTabButton is { } symbolButton) symbolButton.Visible = !inContext;
        if (_addDrawingObjectTabButton is { } addButton) addButton.Visible = !inContext;
        UpdateWorkspaceHeaderHeight();
        // The breadcrumb already ends in the symbol name, so the caption would repeat it.
        RefreshDrawingObjectNameVisibility(inContext);
    }

    /// <summary>
    /// The workspace header holds the workspace tabs plus the symbol row. The symbol row is
    /// hidden outside Basic Drawing, so the header shrinks with it instead of reserving an
    /// empty band above the canvas. With the tool palette docked to the left, a wide enough
    /// tab row folds the symbol controls into that row, so Basic Drawing keeps the same
    /// header height as Scene &amp; Animation. The row is taller while a symbol or block-chunk
    /// breadcrumb is shown because it then reserves a horizontal scrollbar.
    /// </summary>
    private void UpdateWorkspaceHeaderHeight()
    {
        // Layout sub-steps (tab measurement, row sizing) can call back here; remember the
        // request and re-apply once instead of dropping it and leaving a stale row.
        if (_updatingWorkspaceHeader)
        {
            _workspaceHeaderLayoutQueued = true;
            return;
        }

        _updatingWorkspaceHeader = true;
        try
        {
            do
            {
                _workspaceHeaderLayoutQueued = false;
                ApplyWorkspaceHeaderLayout();
            }
            while (_workspaceHeaderLayoutQueued);
        }
        finally
        {
            _updatingWorkspaceHeader = false;
        }
    }

    private void ApplyWorkspaceHeaderLayout()
    {
        var inContext = IsSymbolEditing || ActiveBlockChunkBreadcrumb is not null;
        var rowHeight = ScaleDrawingObjectTabMetric(inContext ? 54 : 36);
        if (_drawingObjectRow.Height != rowHeight) _drawingObjectRow.Height = rowHeight;
        var tabHeight = _workspaceTabs.Height > 0
            ? _workspaceTabs.Height
            : ScaleResponsive(38, DeviceDpi / 96d);
        // The top tool palette lives in the symbol row band; keep that band reserved for it
        // even when the symbol row itself is hidden.
        var reservesRow = _drawingObjectRow.Visible
            || _applicationSettings.ToolbarPosition == ToolbarPosition.Top;
        var inline = ApplyDrawingObjectRowLayout(inContext, tabHeight, rowHeight);
        var height = tabHeight + (reservesRow && !inline ? rowHeight : 0);
        if (_workspaceHeader.Height != height) _workspaceHeader.Height = height;
        LayoutVaultDrawer();
    }

    /// <summary>
    /// Places the symbol row either as its own band under the tabs or, when the left tool
    /// palette leaves enough room, inside the tab row so both workspaces share one height.
    /// </summary>
    private bool ApplyDrawingObjectRowLayout(bool inContext, int tabHeight, int rowHeight)
    {
        if (_drawingObjectRow.ColumnStyles.Count < 2) return false;
        var scale = DeviceDpi / 96d;
        var inline = ResolveInlineDrawingObjectRowMode(inContext, scale);
        _inlineDrawingObjectNameAllowed = true;
        if (inline)
        {
            var actions = _workspaceTabs.WorkbenchActionsBounds;
            // End the row at the grid controls so the toggles sit next to 网格 instead of
            // leaving a band of empty header between them.
            var rowRight = Math.Max(actions.Left + 1, _workspaceTabs.WorkbenchActionsRightEdge);
            var rowWidth = Math.Max(1, rowRight - actions.Left);
            _drawSnappingStrip.Visible = true;
            // The inline row has no space for the vu/degree editors; they stay reachable
            // from the snap options menu.
            _drawSnappingStrip.SetCompact(true);
            _drawingObjectRow.ColumnStyles[1].Width = 0;
            FitDrawingObjectNameToInlineRow(rowWidth, 0, scale);
            _drawingObjectRow.Dock = DockStyle.None;
            _drawingObjectRow.SetBounds(
                actions.Left,
                Math.Max(0, (tabHeight - rowHeight) / 2),
                rowWidth,
                rowHeight);
            _drawingObjectRow.BringToFront();
            if (!ReferenceEquals(_drawSnappingStrip.Parent, _stageMetrics))
                _stageMetrics.Controls.Add(_drawSnappingStrip);
            _drawSnappingStrip.Dock = DockStyle.None;
            _drawSnappingStrip.BringToFront();
            _lastWorkbenchActionsBounds = actions;
        }
        else
        {
            _drawingObjectNameLabel.Width = _drawingObjectNameNaturalWidth;
            _drawingObjectRow.Dock = DockStyle.Bottom;
            _drawSnappingStrip.Visible = true;
            _drawSnappingStrip.SetOverflowMode(false);
            _drawSnappingStrip.SetCompact(true);
            if (!ReferenceEquals(_drawSnappingStrip.Parent, _stageMetrics))
            {
                _drawSnappingStrip.Dock = DockStyle.None;
                _stageMetrics.Controls.Add(_drawSnappingStrip);
            }

            _drawSnappingStrip.Dock = DockStyle.None;
            _drawingObjectRow.ColumnStyles[1].Width = 0;
            _lastWorkbenchActionsBounds = _workspaceTabs.WorkbenchActionsBounds;
        }

        _drawSnappingStrip.Visible = _drawingObjectRow.Visible;
        _stageMetrics.PerformLayout();
        RefreshDrawingObjectNameVisibility(inContext);
        return inline;
    }

    private bool ResolveInlineDrawingObjectRowMode(bool inContext, double scale)
    {
        if (_applicationSettings.ToolbarPosition != ToolbarPosition.Left
            || !_drawingObjectRow.Visible
            // A breadcrumb scrolls horizontally and keeps its own band.
            || inContext)
        {
            return false;
        }

        var actions = _workspaceTabs.WorkbenchActionsBounds;
        var gap = ScaleResponsive(12, scale);
        var fixedTabs = MeasureDrawingObjectTabsWidth(includeName: false);
        var minimumName = ScaleResponsive(36, scale) + _drawingObjectNameLabel.Margin.Horizontal;
        return actions.Width >= fixedTabs + minimumName + gap;
    }

    /// <summary>
    /// Gives the caption the free space left of the snapping toggles. A narrow remainder is
    /// ellipsized instead of dropped so the edited target always stays recognizable.
    /// </summary>
    private void FitDrawingObjectNameToInlineRow(int actionsWidth, int snappingWidth, double scale)
    {
        if (_drawingObjectNameLabel.Text.Length == 0)
        {
            _drawingObjectNameLabel.Width = _drawingObjectNameNaturalWidth;
            return;
        }

        var room = actionsWidth - snappingWidth - ScaleResponsive(12, scale)
            - MeasureDrawingObjectTabsWidth(includeName: false)
            - _drawingObjectNameLabel.Margin.Horizontal;
        var minimum = ScaleResponsive(36, scale);
        if (room < minimum)
        {
            _inlineDrawingObjectNameAllowed = false;
            _drawingObjectNameLabel.Width = _drawingObjectNameNaturalWidth;
            return;
        }

        var natural = _drawingObjectNameNaturalWidth > 0
            ? _drawingObjectNameNaturalWidth
            : _drawingObjectNameLabel.Width;
        _drawingObjectNameLabel.Width = Math.Min(natural, room);
    }

    private int MeasureDrawingObjectTabsWidth(bool includeName)
    {
        var width = _drawingObjectTabs.Padding.Horizontal;
        if (_activeDrawingObjectTabButton is { Visible: true } scope)
            width += scope.Width + scope.Margin.Horizontal;
        if (includeName
            && _drawingObjectNameLabel.Text.Length > 0
            && _drawingObjectTabs.Controls.Contains(_drawingObjectNameLabel))
        {
            var nameWidth = _drawingObjectNameNaturalWidth > 0
                ? _drawingObjectNameNaturalWidth
                : _drawingObjectNameLabel.Width;
            width += nameWidth + _drawingObjectNameLabel.Margin.Horizontal;
        }

        if (_addDrawingObjectTabButton is { Visible: true } add)
            width += add.Width + add.Margin.Horizontal;
        return width;
    }

    private void RefreshDrawingObjectNameVisibility(bool inContext)
    {
        var wanted = !inContext
            && _drawingObjectNameLabel.Text.Length > 0
            && _drawingObjectTabs.Controls.Contains(_drawingObjectNameLabel);
        var visible = wanted && _inlineDrawingObjectNameAllowed;
        if (_drawingObjectNameLabel.Visible != visible) _drawingObjectNameLabel.Visible = visible;
    }
}
