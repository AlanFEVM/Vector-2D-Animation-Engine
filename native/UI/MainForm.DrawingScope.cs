namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private string _currentScopeDrawingObjectId = "";

    private bool IsOpenDrawingScope => ActiveDrawingObject()?.IsOpenCanvas == true;

    private void ShowDrawingScopeMenu(Control anchor)
    {
        var menu = new AnimatedContextMenuStrip();
        var free = new ToolStripMenuItem(UiLocalization.T("Free Canvas"))
        {
            Checked = IsOpenDrawingScope,
            ToolTipText = UiLocalization.T("Draw freely; create reusable symbols from selected artwork")
        };
        var symbol = new ToolStripMenuItem(UiLocalization.T("Symbol Canvas"))
        {
            Checked = !IsOpenDrawingScope,
            Enabled = _drawingObjects.Any(item => item.IsLibrarySymbol),
            ToolTipText = UiLocalization.T("Edit the last active symbol without changing the free canvas")
        };
        free.Click += (_, _) => SwitchDrawingScope(current: false);
        symbol.Click += (_, _) => SwitchDrawingScope(current: true);
        menu.Items.AddRange(new ToolStripItem[] { free, symbol });
        // WinForms still uses the menu handle after raising Closed.
        menu.Closed += (_, _) => menu.BeginInvoke((Action)menu.Dispose);
        _toolTip.HideTip();
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ShowNewSymbolMenu(Control anchor)
    {
        var menu = new AnimatedContextMenuStrip();
        var empty = new ToolStripMenuItem(UiLocalization.T("New Blank Symbol"))
        {
            ToolTipText = UiLocalization.T("Create an empty reusable symbol and open it for editing")
        };
        empty.Click += (_, _) => AddBlankDrawingObject();
        var selection = new ToolStripMenuItem(UiLocalization.T("Create Symbol from Selection"))
        {
            Enabled = CanConvertStageSelectionToSymbol(),
            ToolTipText = UiLocalization.T(IsOpenDrawingScope
                ? "Copy selected artwork to a symbol; keep the free canvas unchanged"
                : "Convert selected artwork to a reusable symbol (F8)")
        };
        selection.Click += (_, _) => ConvertStageSelectionToSymbol();
        menu.Items.AddRange(new ToolStripItem[] { empty, selection });
        menu.Closed += (_, _) => menu.BeginInvoke((Action)menu.Dispose);
        _toolTip.HideTip();
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void AddBlankDrawingObject()
    {
        if (!CommitTextEdit()) return;
        StopPlayback();
        FinishPointerInteractionForFrameChange();
        if (!TryAskNewSymbolName(out var name)) return;
        _project.AddDrawingObject(name);
        SelectDrawingObject(_drawingObjects.Count - 1);
        _stage.Focus();
    }

    private void SwitchDrawingScope(bool current, bool notifyWhenUnavailable = true)
    {
        if (_workspaceTabs.SelectedView != WorkspaceView.BasicDrawing || !CommitTextEdit())
        {
            BuildDrawingObjectTabs();
            return;
        }
        if (current == !IsOpenDrawingScope) return;
        StopPlayback();
        FinishPointerInteractionForFrameChange();
        DrawingObjectDefinition? target;
        if (current)
        {
            target = _drawingObjects.FirstOrDefault(item => item.IsLibrarySymbol
                && item.Id == _currentScopeDrawingObjectId)
                ?? _drawingObjects.FirstOrDefault(item => item.IsLibrarySymbol);
        }
        else
        {
            if (ActiveDrawingObject() is { IsOpenCanvas: false } active)
                _currentScopeDrawingObjectId = active.Id;
            target = _project.GetOrCreateOpenCanvas();
        }
        if (target is null)
        {
            BuildDrawingObjectTabs();
            if (notifyWhenUnavailable)
            {
                ModernMessageDialog.Show(this,
                    UiLocalization.T("There are no symbols yet. Create one from the library or with the Add Symbol button."),
                    UiLocalization.T("Add Symbol"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return;
        }
        _activeDrawingObjectIndex = _drawingObjects.ToList().IndexOf(target);
        BindActiveDrawingObjectScene(resetView: false);
        BuildDrawingObjectTabs();
        _stage.Focus();
    }

    private bool AddOpenCanvasSelectionToSymbol()
    {
        if (_workspaceTabs.SelectedView != WorkspaceView.BasicDrawing
            || !IsOpenDrawingScope || DrawingToolsBlocked() || !CommitTextEdit()) return false;
        StopPlayback();
        FinishPointerInteractionForFrameChange();
        var targets = SelectedActiveDrawingObjectIndices();
        if (targets.Length == 0 || SelectedSceneInstances().Count > 0)
        {
            ShowOpenCanvasSelectionMessage();
            return false;
        }
        var snapshot = _scene.CreateSnapshot();
        var isolated = new VectorScene();
        isolated.RestoreSnapshot(snapshot);
        isolated.EditFrame = _frame;
        if (_selectedElements.Count > 0)
        {
            var materialized = isolated.MaterializeSelectedParts(
                _selectedElements.Select(hit => hit.Key).ToArray(), _frame);
            if (!materialized.Success || materialized.Parts.Length == 0)
            {
                ShowOpenCanvasSelectionMessage();
                return false;
            }
            targets = materialized.Parts.Select(part => part.Result.ObjectIndex).Distinct().ToArray();
        }
        VectorScene selection;
        try
        {
            selection = isolated.CreateStaticSelectionScene(targets, _frame);
        }
        catch (InvalidOperationException)
        {
            ShowOpenCanvasSelectionMessage();
            return false;
        }
        if (!TryAskNewSymbolName(out var name)) return false;
        var symbol = _project.AddSymbolFromOpenCanvasSelection(selection, name);
        PushUndoSnapshot(snapshot, createdDrawingObjectId: symbol.Id);
        _currentScopeDrawingObjectId = symbol.Id;
        RefreshDrawingObjectAssetPresentation();
        _stage.Focus();
        return true;
    }

    private bool TryAskNewSymbolName(out string name) => DrawingObjectNameDialog.TryAsk(
        this, "Add Symbol", "Symbol name", _project.GetNextSymbolName(), out name, "Add Symbol");

    private void ShowOpenCanvasSelectionMessage()
    {
        ModernMessageDialog.Show(this,
            UiLocalization.T("Select drawing shapes from one unlocked drawing layer to add a symbol. Nested instances are not supported."),
            UiLocalization.T("Add Symbol"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
