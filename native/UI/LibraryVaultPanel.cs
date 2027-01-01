using System.Diagnostics;
using System.Text.Json;

namespace VectorAnimationEngine;

internal sealed class VaultItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "Item";
    public string Name { get; set; } = "Untitled";
    public string Detail { get; set; } = "";
    public string Payload { get; set; } = "";
    public string ReferenceKind { get; set; } = "";
    public string ReferenceId { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

internal sealed class ProjectAssetFolderRequestedEventArgs(string folderId) : EventArgs
{
    public string FolderId { get; } = folderId;
}

internal sealed class ProjectAssetFolderCreateRequestedEventArgs(string parentFolderId) : EventArgs
{
    public string ParentFolderId { get; } = parentFolderId;
}

internal sealed class ProjectAssetMoveRequestedEventArgs(string assetId, string targetFolderId) : EventArgs
{
    public string AssetId { get; } = assetId;
    public string TargetFolderId { get; } = targetFolderId;
}

internal sealed class DrawingObjectAssetTagsRequestedEventArgs(string drawingObjectId) : EventArgs
{
    public string DrawingObjectId { get; } = drawingObjectId;
}

internal sealed class DrawingObjectSvgExportRequestedEventArgs(string drawingObjectId) : EventArgs
{
    public string DrawingObjectId { get; } = drawingObjectId;
}

internal sealed class DrawingObjectSymbolExportRequestedEventArgs(string drawingObjectId) : EventArgs
{
    public string DrawingObjectId { get; } = drawingObjectId;
}

internal sealed class DrawingObjectSymbolImportRequestedEventArgs(string[] fileNames) : EventArgs
{
    public IReadOnlyList<string> FileNames { get; } = fileNames;
}

/// <summary>File paths a host should import for one asset category.</summary>
internal sealed class AssetFileImportRequestedEventArgs(string[] fileNames) : EventArgs
{
    public IReadOnlyList<string> FileNames { get; } = fileNames;
}

/// <summary>
/// A shell drop classified by asset kind. Categories are disjoint, so a mixed selection
/// from Explorer is imported once per owning importer.
/// </summary>
internal readonly record struct DroppedAssetFiles(
    string[] SymbolFiles,
    string[] ImageFiles,
    string[] SvgFiles);

internal sealed class DrawingObjectAssetTagAssignmentRequestedEventArgs(
    string drawingObjectId,
    string tagId,
    bool assigned) : EventArgs
{
    public string DrawingObjectId { get; } = drawingObjectId;
    public string TagId { get; } = tagId;
    public bool Assigned { get; } = assigned;
}

internal sealed record ProjectAssetFolderDragData(string ProjectId, string FolderId);

internal sealed class VaultBatchActionEventArgs(string action, string[] symbolIds, string[] imageIds,
    string[] svgIds, string[] folderIds, string targetFolderId = "") : EventArgs
{
    public string Action { get; } = action;
    public string[] SymbolIds { get; } = symbolIds;
    public string[] ImageIds { get; } = imageIds;
    public string[] SvgIds { get; } = svgIds;
    public string[] FolderIds { get; } = folderIds;
    public string TargetFolderId { get; } = targetFolderId;
}

internal sealed partial class LibraryVaultPanel : UserControl
{
    private readonly ListView _library = new();
    private readonly TreeView _projectObjects = new AssetTreeView();
    private readonly ListView _vault = new();
    private readonly AnimatedContextMenuStrip _projectObjectMenu = new();
    private readonly Panel _contentHost = new();
    private readonly Label _vaultSummary = new();
    private readonly ToolTip _toolTip = new();
    private readonly List<VaultItem> _vaultItems = [];
    private readonly System.Windows.Forms.Timer _hoverTimer = new() { Interval = 220 };
    private readonly SvgIconButton _newFolderButton = new(SvgIconKind.AssetFolderPlus)
    {
        IsHeaderAction = true,
        AccessibleName = "New Folder"
    };
    private Button? _openButton;
    private VectorProject? _project;
    private VectorScene? _scene;
    private Func<int>? _selectedObjectProvider;
    private Func<int>? _frameProvider;
    private VaultPreviewForm? _preview;
    private ListView? _hoverList;
    private int _hoverIndex = -1;
    private TreeNode? _hoverProjectNode;
    private bool _syncingSelection;
    private readonly HashSet<TreeNode> _multiSelectedNodes = new();
    private TreeNode? _treeSelectionAnchor;
    private bool _treeMouseSelectionActive;
    private TreeNode? _dragOriginNode;
    private bool _applyingTreeSelection;
    private bool _projectRowsDirty = true;
    private bool _resetProjectTreeState;
    private (HashSet<string> ExpandedIds, string TopKey)? _beforeFiltering;
    private int _projectObjectUpdateDepth;
    private ProjectRowsFingerprint _projectRowsFingerprint;
    private string _activeDrawingObjectId = "";
    private string _selectedProjectDrawingObjectId = "";
    private string _selectedAssetFolderId = "";
    private VaultSource _activeSource = VaultSource.Project;

    private sealed class AssetTreeView : TreeView
    {
        private const int TvsNoHorizontalScroll = 0x8000;

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.Style |= TvsNoHorizontalScroll;
                return parameters;
            }
        }
    }

    private sealed record VaultRow(
        VaultItem Item,
        DrawingObjectDefinition? DrawingObject,
        bool IsProjectObject,
        ProjectAssetFolder? Folder = null,
        ExternalSvgAssetDefinition? ExternalSvgAsset = null,
        bool ExternalSvgMissing = false,
        ImageAssetDefinition? ImageAsset = null,
        bool ImageAssetMissing = false,
        SceneDefinition? BlockScene = null,
        SceneBlockChunk? BlockChunk = null,
        int? BlockChunkSlab = null) : ITreeNodeTrailingColorSource, ITreeNodeLeadingIconSource
    {
        public IReadOnlyList<Color> TrailingColors { get; set; } = [];
        public SvgIconKind LeadingIcon => BlockScene is not null
            ? BlockChunk.HasValue ? SvgIconKind.InspectorScene : SvgIconKind.AssetFolder
            : ExternalSvgAsset is not null
            ? ExternalSvgMissing ? SvgIconKind.Warning : SvgIconKind.AssetSvg
            : ImageAsset is not null
                ? ImageAssetMissing ? SvgIconKind.Warning : SvgIconKind.AssetImage
                : Folder is not null ? SvgIconKind.AssetFolder : SvgIconKind.AssetSymbol;
    }
    private readonly record struct ProjectRowsFingerprint(
        int ObjectCount,
        int FolderCount,
        int ExternalSvgAssetCount,
        int ImageAssetCount,
        int Hash);

    private enum VaultSource
    {
        Library,
        Project,
        Stored
    }

    public event EventHandler<DrawingObjectOpenRequestedEventArgs>? DrawingObjectOpenRequested;
    internal event Action<SceneDefinition, SceneBlockChunk>? BlockChunkOpenRequested;
    public event EventHandler<DrawingObjectAssetRequestedEventArgs>? DrawingObjectRenameRequested;
    public event EventHandler<DrawingObjectAssetRequestedEventArgs>? DrawingObjectDuplicateRequested;
    public event EventHandler<DrawingObjectAssetRequestedEventArgs>? DrawingObjectDeleteRequested;
    public event EventHandler<DrawingObjectSvgExportRequestedEventArgs>? DrawingObjectSvgExportRequested;
    public event EventHandler<DrawingObjectSymbolExportRequestedEventArgs>? DrawingObjectSymbolExportRequested;
    public event EventHandler<DrawingObjectSymbolImportRequestedEventArgs>? DrawingObjectSymbolImportRequested;
    public event EventHandler<ProjectAssetFolderCreateRequestedEventArgs>? AssetFolderCreateRequested;
    public event EventHandler<ProjectAssetFolderRequestedEventArgs>? AssetFolderRenameRequested;
    public event EventHandler<ProjectAssetFolderRequestedEventArgs>? AssetFolderDuplicateRequested;
    public event EventHandler<ProjectAssetFolderRequestedEventArgs>? AssetFolderDeleteRequested;
    public event EventHandler<ImageAssetRequestedEventArgs>? ImageAssetRenameRequested;
    public event EventHandler<ExternalSvgAssetRequestedEventArgs>? ExternalSvgAssetRenameRequested;
    public event EventHandler<VaultBatchActionEventArgs>? AssetBatchActionRequested;
    public event EventHandler<ProjectAssetMoveRequestedEventArgs>? LibraryAssetMoveRequested;
    public event EventHandler<ProjectAssetMoveRequestedEventArgs>? DrawingObjectMoveRequested;
    public event EventHandler<ProjectAssetMoveRequestedEventArgs>? AssetFolderMoveRequested;
    public event EventHandler<DrawingObjectAssetTagsRequestedEventArgs>? DrawingObjectAssetTagsRequested;
    public event EventHandler<DrawingObjectAssetTagAssignmentRequestedEventArgs>? DrawingObjectAssetTagAssignmentRequested;

    internal static int ResolvePreviewFrame(
        int initialFrame,
        int frameCount,
        decimal playbackFps,
        TimeSpan elapsed)
    {
        var count = Math.Max(1, frameCount);
        if (count == 1) return 0;

        var start = Math.Clamp(initialFrame, 0, count - 1);
        var fps = Math.Clamp(playbackFps, 1m, 120m);
        var elapsedTicks = Math.Max(0, elapsed.Ticks);
        var advancedFrames = decimal.Floor(elapsedTicks * fps / TimeSpan.TicksPerSecond);
        var offset = (int)(advancedFrames % count);
        return (int)(((long)start + offset) % count);
    }

    internal static int PreviewTimerIntervalMilliseconds(decimal playbackFps)
    {
        var fps = Math.Clamp(playbackFps, 1m, 120m);
        var halfFrameMilliseconds = decimal.Floor(500m / fps);
        return Math.Clamp((int)halfFrameMilliseconds, 8, 50);
    }

    internal static Rectangle ExpandPreviewAnchor(Rectangle sourceScreenBounds, Rectangle rowScreenBounds)
    {
        return new Rectangle(
            sourceScreenBounds.Left,
            rowScreenBounds.Top,
            Math.Max(1, sourceScreenBounds.Width),
            Math.Max(1, rowScreenBounds.Height));
    }

    public LibraryVaultPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        Padding = new Padding(6, 4, 6, 2);

        Theme.StyleToolTip(_toolTip);
        BuildVaultWorkspace();
        _hoverTimer.Tick += (_, _) => ShowPendingPreview();
        VisibleChanged += (_, _) =>
        {
            if (!Visible)
            {
                HidePreview(clearContent: true);
                return;
            }
            // Reopening alone does not invalidate rows. External files may change while hidden.
            if (!_projectRowsDirty && ProjectAssetAvailabilityChanged()) _projectRowsDirty = true;
            RefreshProjectObjects();
        };
        UiLocalization.Watch(this);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        // The drawer hosts this panel as a rounded card, so the old top seam would read as a
        // second border inside the card frame.
    }

    public void BindScene(VectorScene scene, Func<int> selectedObjectProvider)
    {
        _scene = scene;
        _selectedObjectProvider = selectedObjectProvider;
    }

    public void BindProject(VectorProject project, Func<int>? frameProvider = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!ReferenceEquals(_project, project))
        {
            ClearAssetThumbnails();
            if (_project is not null) _project.Changed -= ProjectChanged;
            HidePreview(clearContent: true);
            _project = project;
            _resetProjectTreeState = true;
            _beforeFiltering = null;
            _project.Changed += ProjectChanged;
            _activeDrawingObjectId = "";
            _selectedProjectDrawingObjectId = "";
            _selectedAssetFolderId = "";
            _selectedExternalSvgAssetId = "";
            _selectedImageAssetId = "";
            SelectAssetCategory(AssetCategory.BasicSymbols, refresh: false);
            _projectRowsDirty = true;
        }

        _frameProvider = frameProvider;
        RefreshProjectObjects();
    }

    public void SetActiveDrawingObject(string? drawingObjectId)
    {
        var next = drawingObjectId ?? "";
        var drawingObject = _project?.DrawingObjects.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, next, StringComparison.Ordinal));
        var category = CategoryForDrawingObject(drawingObject);
        if (string.Equals(_activeDrawingObjectId, next, StringComparison.Ordinal)
            && _activeAssetCategory == category)
        {
            return;
        }
        SelectAssetCategory(category, refresh: false);
        _activeDrawingObjectId = next;
        _selectedProjectDrawingObjectId = next;
        _selectedAssetFolderId = "";
        HidePreview(clearContent: true);
        if (_projectRowsDirty) RefreshProjectObjects();
        else
        {
            SynchronizeProjectObjectSelection();
            UpdateActionButtons();
        }
        _projectObjects.SelectedNode?.EnsureVisible();
    }

    public void SelectAssetFolder(string? folderId)
    {
        _selectedAssetFolderId = folderId ?? "";
        _selectedProjectDrawingObjectId = "";
        SynchronizeProjectObjectSelection();
        _projectObjects.SelectedNode?.EnsureVisible();
    }

    public void BeginProjectObjectUpdate() => _projectObjectUpdateDepth++;

    public void EndProjectObjectUpdate()
    {
        if (_projectObjectUpdateDepth == 0) return;
        if (--_projectObjectUpdateDepth == 0) RefreshProjectObjects();
    }

    public void RefreshProjectObjects()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(RefreshProjectObjects);
            return;
        }

        if (_projectObjectUpdateDepth > 0)
        {
            _projectRowsDirty = true;
            return;
        }

        var fingerprint = CreateProjectRowsFingerprint(out var thumbnailRevision);
        if (_projectRowsDirty || fingerprint != _projectRowsFingerprint)
        {
            HidePreview(clearContent: true);
            RebuildProjectObjectRows(fingerprint);
            UpdateVaultSummary();
        }
        else if (_assetThumbnailRevision != thumbnailRevision)
        {
            // Geometry can change without affecting row labels or selection.
            ClearAssetThumbnails(clearImages: false);
        }
        _assetThumbnailRevision = thumbnailRevision;
        UpdateActionButtons();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_project is not null) _project.Changed -= ProjectChanged;
            _hoverTimer.Dispose();
            _assetSearchTimer.Dispose();
            _assetNameFont.Dispose();
            _assetDetailFont.Dispose();
            _projectObjectMenu.Dispose();
            _toolTip.Dispose();
            _preview?.Dispose();
            ClearAssetThumbnails();
            _imageThumbnailCancellation.Cancel();
            _imageThumbnailCancellation.Dispose();
        }

        base.Dispose(disposing);
    }

    private void ProjectChanged(object? sender, EventArgs e)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => ProjectChanged(sender, e));
            return;
        }

        ClearAssetThumbnails();
        if (!Visible) return;
        RefreshProjectObjects();
    }

    private void BuildVaultWorkspace()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        Controls.Add(layout);

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            ColumnCount = 4,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Paint += (_, e) =>
        {
            using var divider = new Pen(SystemInformation.HighContrast ? SystemColors.ControlText : Theme.Mix(Theme.Panel, Theme.Text, 0.16f));
            e.Graphics.DrawLine(divider, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        header.Controls.Add(BuildAssetCategoryBar(), 0, 0);
        _vaultSummary.Dock = DockStyle.Fill;
        _vaultSummary.ForeColor = Theme.PanelSecondaryText;
        _vaultSummary.BackColor = Theme.Panel;
        _vaultSummary.Font = Theme.UiFont(8.5f, FontStyle.Bold);
        _vaultSummary.TextAlign = ContentAlignment.MiddleCenter;
        _vaultSummary.AutoEllipsis = true;
        _vaultSummary.Margin = new Padding(0, 0, 4, 4);
        _vaultSummary.AccessibleName = "Project asset count";
        header.Controls.Add(_vaultSummary, 1, 0);
        _newFolderButton.Dock = DockStyle.Fill;
        _newFolderButton.Margin = new Padding(1, 0, 1, 4);
        _newFolderButton.Click += (_, _) => RequestPrimaryAssetCreation();
        header.Controls.Add(_newFolderButton, 2, 0);
        Theme.StyleToolbarButton(_newFolderButton);
        _toolTip.SetToolTip(_newFolderButton, "New Folder");

        _openButton = new SvgIconButton(SvgIconKind.AssetOpen)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(1, 0, 1, 4),
            IsHeaderAction = true,
            AccessibleName = "Open selected symbol"
        };
        _openButton.Click += (_, _) => OpenSelectedVaultItem();
        header.Controls.Add(_openButton, 3, 0);
        Theme.StyleToolbarButton(_openButton);
        _toolTip.SetToolTip(_openButton, "Open selected symbol");
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(BuildAssetFilterBar(), 0, 1);

        _contentHost.Dock = DockStyle.Fill;
        _contentHost.BackColor = Theme.Panel;
        _contentHost.Margin = Padding.Empty;
        _contentHost.Padding = new Padding(3);
        _contentHost.Paint += (_, e) =>
        {
            using var surface = new SolidBrush(Theme.Field);
            using var edge = new Pen(SystemInformation.HighContrast ? SystemColors.ControlText : Theme.Mix(Theme.Field, Theme.Text, 0.12f));
            Theme.PaintUiSurface(e.Graphics, surface, edge, _contentHost.ClientRectangle);
        };
        layout.Controls.Add(_contentHost, 0, 2);
        var footer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        footer.Controls.Add(BuildAssetFooter());
#if !EXCLUDE_BENCHMARKS
        var characters = new Button
        {
            Text = PluginUi.Text("Characters", "角色工作台"),
            Dock = DockStyle.Right, Width = 96, Margin = Padding.Empty
        };
        Theme.StyleToolbarButton(characters);
        characters.Click += (_, _) => CharactersRequested?.Invoke();
        footer.Controls.Add(characters);
#endif
        layout.Controls.Add(footer, 0, 3);
        ConfigureContentLists();

        ActivateSource(VaultSource.Project, refresh: false);
    }

#if !EXCLUDE_BENCHMARKS
    internal event Action? CharactersRequested;
    internal Func<bool>? SelectingCharacterAssets { get; set; }
    internal void ShowCharacterAssets()
    {
        if (_activeSource != VaultSource.Project) ActivateSource(VaultSource.Project);
    }
#endif

    private void ConfigureContentLists()
    {
        ConfigureProjectTree();
        ConfigureProjectObjectMenu();

        _projectObjects.Dock = DockStyle.Fill;
        _projectObjects.Margin = Padding.Empty;
        _contentHost.Controls.Add(_projectObjects);
    }

    private void ActivateSource(VaultSource source, bool refresh = true)
    {
        _activeSource = source;
        HidePreview(clearContent: true);
        if (refresh && source == VaultSource.Project) RefreshProjectObjects();

        _library.Visible = source == VaultSource.Library;
        _projectObjects.Visible = source == VaultSource.Project;
        _vault.Visible = source == VaultSource.Stored;
        Control activeList = source switch
        {
            VaultSource.Library => _library,
            VaultSource.Project => _projectObjects,
            _ => _vault
        };
        activeList.BringToFront();

        UpdateActionButtons();
    }

    private static void ConfigureList(ListView list)
    {
        Theme.StyleListView(list);
        list.ShowItemToolTips = false;
    }

    private static void ConfigureResponsiveColumns(ListView list, int preferredFirstColumnWidth)
    {
        void ResizeColumns() => ResizeResponsiveColumns(list, preferredFirstColumnWidth);

        list.Resize += (_, _) => ResizeColumns();
        list.ClientSizeChanged += (_, _) => ResizeColumns();
        ResizeColumns();
    }

    private static void ResizeResponsiveColumns(ListView list, int preferredFirstColumnWidth)
    {
        if (list.Columns.Count < 2 || list.ClientSize.Width <= 0) return;
        var available = Math.Max(144, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2);
        var first = Math.Clamp(preferredFirstColumnWidth, 80, Math.Max(80, available - 64));
        list.Columns[0].Width = first;
        list.Columns[1].Width = Math.Max(64, available - first);
    }

    private void ConfigureVaultList(ListView list)
    {
        list.ItemDrag += (_, _) => BeginItemDrag(list);
        list.DoubleClick += (_, _) => OpenSelectedVaultItem();
        list.SelectedIndexChanged += (_, _) => VaultSelectionChanged(list);
        list.MouseMove += (_, e) => UpdateHoverTarget(list, e.Location);
        list.MouseLeave += (_, _) => HidePreview();
        list.MouseWheel += (_, _) => HidePreview();
        list.KeyDown += (_, _) => HidePreview();
    }

    private void ConfigureProjectObjectMenu()
    {
        _projectObjectMenu.ShowItemToolTips = true;
        var newFolder = new ToolStripMenuItem("New Folder");
        var placeOnStage = new ToolStripMenuItem("Place on Stage");
        placeOnStage.Click += (_, _) => PlaceSelectedStageAssets();
        newFolder.Click += (_, _) => RequestNewAssetFolder();
        var folderSeparator = new ToolStripSeparator();
        var rename = new ToolStripMenuItem("Rename");
        rename.Click += (_, _) => RaiseSelectedProjectRenameRequest();
        var duplicate = new ToolStripMenuItem("Duplicate");
        duplicate.Click += (_, _) => { if (!RaiseBatchAction("Duplicate", force: true)) RaiseSelectedProjectDuplicateRequest(); };
        var exportSvg = new ToolStripMenuItem("Export SVG")
        {
            AccessibleName = "Export the selected symbol as an SVG file"
        };
        exportSvg.Click += (_, _) => { if (!RaiseBatchAction("ExportSvg", force: SelectedProjectRow()?.ExternalSvgAsset is not null)) RaiseSelectedDrawingObjectSvgExportRequest(); };
        var exportSymbol = new ToolStripMenuItem("Export Symbol File")
        {
            AccessibleName = "Export the selected symbol as a re-importable symbol file"
        };
        exportSymbol.Click += (_, _) => { if (!RaiseBatchAction("ExportSymbol")) RaiseSelectedDrawingObjectSymbolExportRequest(); };
        var setTags = new ToolStripMenuItem("Set Tags")
        {
            AccessibleName = "Set tags from existing project tags"
        };
        setTags.DropDown.Closing += (_, e) =>
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
        };
        var manageTags = new ToolStripMenuItem("Manage Tags");
        manageTags.Click += (_, _) => { if (!RaiseBatchAction("ManageTags")) RaiseSelectedAssetTagsRequest(); };
        var delete = new ToolStripMenuItem("Delete");
        delete.Click += (_, _) => RequestSelectedDeletion();
        var moveFolder = new ToolStripMenuItem("Move to Folder");
        var deleteSeparator = new ToolStripSeparator();
        _projectObjectMenu.Items.AddRange(new ToolStripItem[]
        {
            newFolder,
            folderSeparator,
            rename,
            duplicate,
            placeOnStage,
            exportSvg,
            exportSymbol,
            setTags,
            manageTags,
            moveFolder,
            deleteSeparator,
            delete
        });
        AppendExternalSvgContextMenuItems(_projectObjectMenu.Items);
        AppendImageContextMenuItems(_projectObjectMenu.Items);
        _projectObjectMenu.Opening += (_, e) =>
        {
            HidePreview();
            var selected = SelectedProjectRow();
            var drawingObjectSelected = selected?.DrawingObject is not null;
            var folderSelected = selected?.Folder is not null;
            var externalSvgSelected = selected?.ExternalSvgAsset is not null;
            var imageSelected = selected?.ImageAsset is not null;
            var hostedAssetSelected = externalSvgSelected || imageSelected;
            var rows = _multiSelectedNodes.Select(node => node.Tag).OfType<VaultRow>().ToArray();
            if (rows.Length == 0 && selected is not null) rows = [selected];
            var multiple = rows.Length > 1;
            placeOnStage.Visible = multiple || drawingObjectSelected;
            placeOnStage.Enabled = SelectedStageAssets() is { Count: > 0 };
            var allAssets = rows.Length > 0 && rows.All(row => row.Folder is null && row.DrawingObject?.IsOpenCanvas != true);
            var allSymbols = rows.Length > 0 && rows.All(row => row.DrawingObject is { IsOpenCanvas: false });
            var svgCompatible = rows.Length > 0 && rows.All(row => row.ExternalSvgAsset is not null || row.DrawingObject is { IsOpenCanvas: false });
            var copyAvailable = rows.Length > 0 && rows.All(row => !row.ImageAssetMissing && !row.ExternalSvgMissing && row.DrawingObject?.IsOpenCanvas != true);
            newFolder.Visible = true;
            folderSeparator.Visible = newFolder.Visible;
            rename.Visible = true;
            rename.Enabled = !multiple && (drawingObjectSelected || folderSelected || hostedAssetSelected);
            duplicate.Visible = multiple || !hostedAssetSelected;
            duplicate.Enabled = copyAvailable;
            exportSvg.Visible = true;
            exportSvg.Enabled = svgCompatible;
            exportSvg.ToolTipText = UiLocalization.T("SVG export supports symbols and SVG assets.");
            exportSymbol.Visible = true;
            exportSymbol.Enabled = allSymbols;
            exportSymbol.ToolTipText = UiLocalization.T("Symbol file export supports symbols only.");
            setTags.Visible = drawingObjectSelected && !multiple;
            setTags.Enabled = setTags.Visible && (_project?.AssetTags.Count ?? 0) > 0;
            PopulateAssetTagAssignmentMenu(setTags, selected?.DrawingObject);
            manageTags.Visible = true;
            manageTags.Enabled = allAssets;
            deleteSeparator.Visible = multiple || drawingObjectSelected || folderSelected;
            delete.Visible = multiple || drawingObjectSelected || folderSelected;
            var selectedSymbolCount = rows.Count(row => row.DrawingObject is { IsOpenCanvas: false });
            delete.Enabled = rows.Length > 0 && !rows.Any(row => row.DrawingObject?.IsOpenCanvas == true)
                && (_project?.DrawingObjects.Count(item => item.IsLibrarySymbol) ?? 0) - selectedSymbolCount >= 1;
            UpdateExternalSvgContextMenu(selected);
            UpdateImageContextMenu(selected);
            if (multiple)
            {
                _useExternalSvgAssetMenuItem.Visible = _relocateExternalSvgAssetMenuItem.Visible = _updateExternalSvgAssetMenuItem.Visible = false;
                _duplicateExternalSvgAssetMenuItem.Visible = _deleteExternalSvgAssetMenuItem.Visible = false;
                _useImageAssetMenuItem.Visible = _imageImportSettingsMenuItem.Visible = _relinkImageAssetMenuItem.Visible = false;
                _updateImageAssetMenuItem.Visible = _duplicateImageAssetMenuItem.Visible = _deleteImageAssetMenuItem.Visible = false;
            }
            moveFolder.Enabled = allAssets;
            while (moveFolder.DropDownItems.Count > 0)
            {
                var item = moveFolder.DropDownItems[0];
                moveFolder.DropDownItems.RemoveAt(0);
                item.Dispose();
            }
            if (_project is not null)
            {
                void AddDestination(string label, string id)
                {
                    var destination = new ToolStripMenuItem(label);
                    destination.Click += (_, _) =>
                    {
                        if (rows.Length > 1)
                        {
                            AssetBatchActionRequested?.Invoke(this, new("Move",
                                rows.Where(row => row.DrawingObject is not null).Select(row => row.DrawingObject!.Id).ToArray(),
                                rows.Where(row => row.ImageAsset is not null).Select(row => row.ImageAsset!.Id).ToArray(),
                                rows.Where(row => row.ExternalSvgAsset is not null).Select(row => row.ExternalSvgAsset!.Id).ToArray(), [], id));
                        }
                        else if (rows.FirstOrDefault() is { } row && (row.DrawingObject?.Id ?? row.ImageAsset?.Id ?? row.ExternalSvgAsset?.Id) is { } assetId)
                            LibraryAssetMoveRequested?.Invoke(this, new(assetId, id));
                    };
                    moveFolder.DropDownItems.Add(destination);
                }
                AddDestination(UiLocalization.T("Library root"), "");
                foreach (var folder in _project.AssetFolders) AddDestination(folder.Name, folder.Id);
            }
        };
        _projectObjects.ContextMenuStrip = _projectObjectMenu;
        _projectObjects.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            HidePreview();
            var node = _projectObjects.GetNodeAt(e.Location);
            if (node is not null && _multiSelectedNodes.Contains(node)) { SetProjectTreeSelectedNode(node); ProjectTreeSelectionChanged(); }
            else ApplyProjectTreeClickSelection(node, Keys.None);
        };
    }

    private void ConfigureProjectTree()
    {
        Theme.StyleTreeView(
            _projectObjects,
            useCustomExpandButtons: true,
            animateRows: false,
            useSolidFocusCue: true,
            ownerDrawRows: true);
        _projectObjects.ItemHeight = Math.Max(1, (int)Math.Round(ProjectAssetRowHeight * DeviceDpi / 96f));
        DpiChangedAfterParent += (_, _) =>
            _projectObjects.ItemHeight = Math.Max(1, (int)Math.Round(ProjectAssetRowHeight * DeviceDpi / 96f));
        _projectObjects.BackColor = Theme.Field;
        _projectObjects.DrawNode += DrawAssetCard;
        _projectObjects.DrawNode += (_, e) =>
        {
            if (_dragOriginNode is null || e.Node is null) return;
            var node = e.Node;
            while (node is not null && node != _dragOriginNode) node = node.Parent;
            if (node is null) return;
            using var veil = new SolidBrush(Color.FromArgb(191, _projectObjects.BackColor));
            e.Graphics.FillRectangle(veil, new Rectangle(0, e.Bounds.Top,
                _projectObjects.ClientSize.Width, e.Bounds.Height));
        };
        Theme.EnableTreeViewMultiSelect(_projectObjects);
        _projectObjects.AllowDrop = true;
        _projectObjects.Dock = DockStyle.Fill;
        _projectObjects.Margin = Padding.Empty;
        _projectObjects.AfterSelect += (_, e) => ProjectTreeAfterSelect(e);
        _projectObjects.MouseDown += ProjectTreeSelectionMouseDown;
        _projectObjects.MouseUp += ProjectTreeSelectionMouseUp;
        _projectObjects.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node.Tag is VaultRow { BlockScene: not null, BlockChunk: null })
            {
                if (!Theme.IsTreeExpandGlyphHit(_projectObjects, e.Node, e.Location)) e.Node.Toggle();
                return;
            }
            if (e.Node.Tag is VaultRow { Folder: not null })
            {
                if (Theme.IsTreeExpandGlyphHit(_projectObjects, e.Node, e.Location)) return;
                if (e.Node.IsExpanded) e.Node.Collapse(ignoreChildren: true);
                else e.Node.Expand();
                return;
            }
            if (e.Node.Tag is VaultRow { ExternalSvgAsset: not null })
            {
                RaiseSelectedExternalSvgAssetRequest(
                    ExternalSvgAssetUseRequested,
                    requireAvailable: true);
                return;
            }
            if (e.Node.Tag is VaultRow { ImageAsset: not null })
            {
                RaiseSelectedImageAssetRequest(
                    ImageAssetPlaceRequested,
                    requireAvailable: true);
                return;
            }
            OpenSelectedVaultItem();
        };
        _projectObjects.ItemDrag += (_, e) => BeginProjectItemDrag(e.Item as TreeNode);
        _projectObjects.DragEnter += (_, e) => e.Effect = ResolveProjectTreeDropEffect(e.Data) & e.AllowedEffect;
        _projectObjects.DragOver += (_, e) => e.Effect = ResolveProjectTreeDropEffect(e.Data) & e.AllowedEffect;
        _projectObjects.DragDrop += (_, e) => CompleteProjectTreeDrop(e);
        _projectObjects.MouseMove += (_, e) => UpdateProjectHoverTarget(e.Location);
        _projectObjects.MouseLeave += (_, _) => HidePreview();
        _projectObjects.MouseWheel += (_, _) => HidePreview();
        _projectObjects.KeyDown += (_, _) => HidePreview();
        _projectObjects.ShowNodeToolTips = true;
    }

    private DrawingObjectDefinition? SelectedProjectDrawingObject()
    {
        return SelectedProjectRow()?.DrawingObject;
    }

    private VaultRow? SelectedProjectRow() => _projectObjects.SelectedNode?.Tag as VaultRow;

    private void RaiseSelectedProjectRenameRequest()
    {
        var row = SelectedProjectRow();
        if (row?.ImageAsset is { } image) { ImageAssetRenameRequested?.Invoke(this, new(image.Id)); return; }
        if (row?.ExternalSvgAsset is { } svg) { ExternalSvgAssetRenameRequested?.Invoke(this, new(svg.Id)); return; }
        if (row?.Folder is not null)
        {
            AssetFolderRenameRequested?.Invoke(this, new ProjectAssetFolderRequestedEventArgs(row.Folder.Id));
            return;
        }
        RaiseProjectObjectAssetRequest(DrawingObjectRenameRequested);
    }

    private void RaiseSelectedProjectDuplicateRequest()
    {
        var row = SelectedProjectRow();
        if (row?.Folder is not null)
        {
            AssetFolderDuplicateRequested?.Invoke(this, new ProjectAssetFolderRequestedEventArgs(row.Folder.Id));
            return;
        }
        RaiseProjectObjectAssetRequest(DrawingObjectDuplicateRequested);
    }

    private void RaiseSelectedDrawingObjectSvgExportRequest()
    {
        var drawingObject = SelectedProjectDrawingObject();
        if (drawingObject is null) return;
        DrawingObjectSvgExportRequested?.Invoke(
            this,
            new DrawingObjectSvgExportRequestedEventArgs(drawingObject.Id));
    }

    private void RaiseSelectedDrawingObjectSymbolExportRequest()
    {
        var drawingObject = SelectedProjectDrawingObject();
        if (drawingObject is null) return;
        DrawingObjectSymbolExportRequested?.Invoke(
            this,
            new DrawingObjectSymbolExportRequestedEventArgs(drawingObject.Id));
    }

    private void RequestNewAssetFolder()    {
        var row = SelectedProjectRow();
        var parentFolderId = row?.Folder?.Id ?? row?.DrawingObject?.AssetFolderId ?? "";
        AssetFolderCreateRequested?.Invoke(this, new ProjectAssetFolderCreateRequestedEventArgs(parentFolderId));
    }

    private void RaiseProjectObjectAssetRequest(EventHandler<DrawingObjectAssetRequestedEventArgs>? requested)
    {
        var drawingObject = SelectedProjectDrawingObject();
        if (drawingObject is null) return;
        requested?.Invoke(this, new DrawingObjectAssetRequestedEventArgs(drawingObject.Id));
    }

    private void RaiseSelectedAssetTagsRequest()
    {
        if (SelectedProjectRow() is { } row && (row.ImageAsset is not null || row.ExternalSvgAsset is not null))
        {
            RaiseBatchAction("ManageTags", force: true);
            return;
        }
        var drawingObject = SelectedProjectDrawingObject();
        if (drawingObject is null) return;
        DrawingObjectAssetTagsRequested?.Invoke(
            this,
            new DrawingObjectAssetTagsRequestedEventArgs(drawingObject.Id));
    }

    private bool RaiseBatchAction(string action, bool force = false)
    {
        var rows = _multiSelectedNodes.Select(node => node.Tag).OfType<VaultRow>().ToArray();
        if (rows.Length == 0 && SelectedProjectRow() is { } selected) rows = [selected];
        if (!force && rows.Length <= 1 || rows.Length == 0) return false;
        AssetBatchActionRequested?.Invoke(this, new(action,
            rows.Where(row => row.DrawingObject is not null).Select(row => row.DrawingObject!.Id).ToArray(),
            rows.Where(row => row.ImageAsset is not null).Select(row => row.ImageAsset!.Id).ToArray(),
            rows.Where(row => row.ExternalSvgAsset is not null).Select(row => row.ExternalSvgAsset!.Id).ToArray(),
            rows.Where(row => row.Folder is not null).Select(row => row.Folder!.Id).ToArray()));
        return true;
    }

    private void RequestSelectedDeletion()
    {
        if (RaiseBatchAction("Delete")) return;
        var row = SelectedProjectRow();
        if (row?.Folder is { } folder) AssetFolderDeleteRequested?.Invoke(this, new(folder.Id));
        else if (row?.ImageAsset is not null) RaiseSelectedImageAssetRequest(ImageAssetDeleteRequested, false);
        else if (row?.ExternalSvgAsset is not null) RaiseSelectedExternalSvgAssetRequest(ExternalSvgAssetDeleteRequested, false);
        else RaiseProjectObjectAssetRequest(DrawingObjectDeleteRequested);
    }

    private static Button AddVaultButton(Control parent, string text, int width, Action action)
    {
        var button = new Button { Text = text, Width = width, Height = 30, Margin = new Padding(0, 0, 6, 6) };
        Theme.StyleButton(button);
        button.Click += (_, _) => action();
        parent.Controls.Add(button);
        return button;
    }

    private void BeginItemDrag(ListView list)
    {
        if (list.SelectedItems.Count == 0) return;
        var tag = list.SelectedItems[0].Tag;
        if (tag is VaultItem libraryItem)
        {
            list.DoDragDrop(libraryItem, DragDropEffects.Copy);
            return;
        }

        if (tag is not VaultRow row) return;
        var data = new DataObject();
        data.SetData(typeof(VaultItem), row.Item);
        if (row.DrawingObject is not null && _project is not null)
        {
            data.SetData(
                typeof(DrawingObjectDragData),
                new DrawingObjectDragData(_project.Id, row.DrawingObject.Id));
        }

        list.DoDragDrop(data, DragDropEffects.Copy);
    }

    private void BeginProjectItemDrag(TreeNode? node)
    {
        if (node?.Tag is not VaultRow row || _project is null) return;
        HidePreview();
        // The drag owns the gesture now; drop any pending click-selection and make sure the
        // dragged row is part of the selection it is dragging.
        _treeMouseSelectionActive = false;
        if (!_multiSelectedNodes.Contains(node))
        {
            SetMultiSelection([node]);
            _treeSelectionAnchor = node;
            ProjectTreeSelectionChanged();
        }
#if !EXCLUDE_BENCHMARKS
        if (_multiSelectedNodes.Count > 1 && SelectingCharacterAssets?.Invoke() == true
            && _multiSelectedNodes.Any(n => n.Tag is VaultRow { Folder: not null }))
        {
            var folders = _multiSelectedNodes.Select(n => (n.Tag as VaultRow)?.Folder?.Id)
                .OfType<string>().ToArray();
            var selected = _multiSelectedNodes.Select(n => (n.Tag as VaultRow)?.DrawingObject?.Id)
                .OfType<string>().ToArray();
            _projectObjects.DoDragDrop(new CharacterSelectionDrag(_project.Id, selected, folders), DragDropEffects.Copy);
            return;
        }
#endif
        if (_multiSelectedNodes.Count > 1 && row.Folder is null)
        {
            if (SelectedStageAssets() is not { Count: > 1 } batch) return;
            var batchData = new DataObject();
            batchData.SetData(typeof(VaultStageDragData), batch);
            _projectObjects.DoDragDrop(batchData, DragDropEffects.Copy);
            return;
        }
        if (row.ExternalSvgAsset is { } externalSvgAsset)
        {
            if (row.ExternalSvgMissing) return;
            var externalSvgData = new DataObject();
            externalSvgData.SetData(
                typeof(ExternalSvgAssetDragData),
                new ExternalSvgAssetDragData(_project.Id, externalSvgAsset.Id));
            _projectObjects.DoDragDrop(externalSvgData, DragDropEffects.Copy);
            return;
        }
        if (row.ImageAsset is { } imageAsset)
        {
            if (row.ImageAssetMissing) return;
            var imageData = new DataObject();
            imageData.SetData(
                typeof(ImageAssetDragData),
                new ImageAssetDragData(_project.Id, imageAsset.Id));
            _projectObjects.DoDragDrop(imageData, DragDropEffects.Copy);
            return;
        }
        var data = new DataObject();
        if (row.Folder is not null)
        {
            data.SetData(
                typeof(ProjectAssetFolderDragData),
                new ProjectAssetFolderDragData(_project.Id, row.Folder.Id));
            DragProjectItem(data, DragDropEffects.Move | DragDropEffects.Copy);
            return;
        }
        if (row.DrawingObject is null) return;

        data.SetData(typeof(VaultItem), row.Item);
        data.SetData(
            typeof(DrawingObjectDragData),
            new DrawingObjectDragData(_project.Id, row.DrawingObject.Id));
        DragProjectItem(data, DragDropEffects.Copy | DragDropEffects.Move);

        void DragProjectItem(DataObject dragData, DragDropEffects effects)
        {
            GiveFeedbackEventHandler feedback = (_, e) =>
            {
                var origin = e.Effect == DragDropEffects.Move ? node : null;
                if (_dragOriginNode == origin) return;
                _dragOriginNode = origin;
                _projectObjects.Invalidate();
                _projectObjects.Update();
            };
            _projectObjects.GiveFeedback += feedback;
            try { _projectObjects.DoDragDrop(dragData, effects); }
            finally
            {
                _projectObjects.GiveFeedback -= feedback;
                _dragOriginNode = null;
                _projectObjects.Invalidate();
            }
        }
    }

    private DragDropEffects ResolveProjectTreeDropEffect(IDataObject? data)
    {
        if (_project is null || data is null) return DragDropEffects.None;
        if (data.GetData(typeof(ProjectAssetFolderDragData)) is ProjectAssetFolderDragData folder
            && string.Equals(folder.ProjectId, _project.Id, StringComparison.Ordinal))
        {
            return DragDropEffects.Move;
        }
        if (data.GetData(typeof(DrawingObjectDragData)) is DrawingObjectDragData drawingObject
            && string.Equals(drawingObject.ProjectId, _project.Id, StringComparison.Ordinal))
        {
            return DragDropEffects.Move;
        }
        return TryResolveDroppedAssetFiles(data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    internal static bool TryResolveDroppedSymbolFiles(IDataObject? data, out string[] fileNames) =>
        TryResolveDroppedFiles(
            data,
            path => string.Equals(
                Path.GetExtension(path),
                DrawingObjectSymbolPackage.FileExtension,
                StringComparison.OrdinalIgnoreCase),
            out fileNames);

    /// <summary>
    /// Splits a shell drop into the asset kinds the library can host. Every file must be a
    /// recognized asset and the whole drop must be one kind: a drop mixing symbol packages,
    /// images or SVG links with each other, or with an unrelated file, is rejected as a
    /// whole so a stray file cannot silently import only part of a selection.
    /// </summary>
    internal static bool TryResolveDroppedAssetFiles(IDataObject? data, out DroppedAssetFiles files)
    {
        files = default;
        if (data?.GetDataPresent(DataFormats.FileDrop) != true
            || data.GetData(DataFormats.FileDrop) is not string[] dropped
            || dropped.Length == 0)
        {
            return false;
        }

        var symbols = new List<string>();
        var images = new List<string>();
        var svgLinks = new List<string>();
        foreach (var path in dropped)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            var extension = Path.GetExtension(path);
            if (string.Equals(extension, DrawingObjectSymbolPackage.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                symbols.Add(path);
            }
            else if (BitmapImageFormats.IsSupportedExtension(extension))
            {
                images.Add(path);
            }
            else if (string.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase))
            {
                svgLinks.Add(path);
            }
            else
            {
                return false;
            }
        }

        var kinds = (symbols.Count > 0 ? 1 : 0) + (images.Count > 0 ? 1 : 0) + (svgLinks.Count > 0 ? 1 : 0);
        if (kinds != 1) return false;
        files = new DroppedAssetFiles(
            symbols.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            images.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            svgLinks.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        return true;
    }

    private static bool TryResolveDroppedFiles(
        IDataObject? data,
        Func<string, bool> accept,
        out string[] fileNames)
    {
        fileNames = [];
        if (data?.GetDataPresent(DataFormats.FileDrop) != true
            || data.GetData(DataFormats.FileDrop) is not string[] files
            || files.Length == 0
            || files.Any(file => string.IsNullOrWhiteSpace(file)
                || !accept(file)
                || !File.Exists(file)))
        {
            return false;
        }

        fileNames = files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return true;
    }

    private void CompleteProjectTreeDrop(DragEventArgs e)
    {
        if (_project is null) return;
        e.Effect = ResolveProjectTreeDropEffect(e.Data) & e.AllowedEffect;
        if (e.Effect == DragDropEffects.None) return;
        var targetFolderId = ProjectTreeDropFolderId(new Point(e.X, e.Y));
        if (e.Data?.GetData(typeof(ProjectAssetFolderDragData)) is ProjectAssetFolderDragData folder
            && string.Equals(folder.ProjectId, _project.Id, StringComparison.Ordinal))
        {
            AssetFolderMoveRequested?.Invoke(
                this,
                new ProjectAssetMoveRequestedEventArgs(folder.FolderId, targetFolderId));
            return;
        }
        if (e.Data?.GetData(typeof(DrawingObjectDragData)) is DrawingObjectDragData drawingObject
            && string.Equals(drawingObject.ProjectId, _project.Id, StringComparison.Ordinal))
        {
            DrawingObjectMoveRequested?.Invoke(
                this,
                new ProjectAssetMoveRequestedEventArgs(drawingObject.DrawingObjectId, targetFolderId));
            return;
        }
        if (!TryResolveDroppedAssetFiles(e.Data, out var files)) return;

        HidePreview();
        // A mixed selection imports through the importer that owns each extension. SVG
        // files become re-read source links (the "External SVG" category), matching how
        // the library stores SVG assets rather than embedding a copy.
        if (files.SymbolFiles.Length > 0)
        {
            DrawingObjectSymbolImportRequested?.Invoke(
                this,
                new DrawingObjectSymbolImportRequestedEventArgs(files.SymbolFiles));
        }
        if (files.ImageFiles.Length > 0)
        {
            ImageAssetFilesDropped?.Invoke(
                this,
                new AssetFileImportRequestedEventArgs(files.ImageFiles));
        }
        if (files.SvgFiles.Length > 0)
        {
            ExternalSvgAssetFilesDropped?.Invoke(
                this,
                new AssetFileImportRequestedEventArgs(files.SvgFiles));
        }
    }

    private string ProjectTreeDropFolderId(Point screenPoint)
    {
        var node = _projectObjects.GetNodeAt(_projectObjects.PointToClient(screenPoint));
        return node?.Tag switch
        {
            VaultRow { Folder: { } folder } => folder.Id,
            VaultRow { DrawingObject: { } drawingObject } => drawingObject.AssetFolderId,
            _ => ""
        };
    }

    private void AddLibraryPreset(string name, string kind, string detail)
    {
        var item = new ListViewItem(name);
        item.SubItems.Add(kind);
        item.Tag = new VaultItem
        {
            Kind = kind,
            Name = name,
            Detail = detail,
            Payload = detail
        };
        _library.Items.Add(item);
    }

    private void AddSelectedLibraryPreset()
    {
        if (_library.SelectedItems.Count == 0) return;
        if (_library.SelectedItems[0].Tag is not VaultItem preset) return;
        AddVaultItem(CopyVaultItem(preset));
        ActivateSource(VaultSource.Stored, refresh: false);
    }

    private void StoreSelectedProjectObject()
    {
        if (SelectedProjectRow() is not VaultRow { IsProjectObject: true } row) return;
        AddVaultItem(CopyVaultItem(row.Item));
        ActivateSource(VaultSource.Stored, refresh: false);
    }

    private void EnableVaultDrop(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += (_, e) =>
        {
            e.Effect = e.Data?.GetDataPresent(typeof(VaultItem)) == true ? DragDropEffects.Copy : DragDropEffects.None;
        };
        control.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(typeof(VaultItem)) is not VaultItem item) return;
            AddVaultItem(CopyVaultItem(item));
        };
    }

    private static VaultItem CopyVaultItem(VaultItem item)
    {
        return new VaultItem
        {
            Kind = item.Kind,
            Name = item.Name,
            Detail = item.Detail,
            Payload = item.Payload,
            ReferenceKind = item.ReferenceKind,
            ReferenceId = item.ReferenceId
        };
    }

    private void CaptureSelectedObject()
    {
        if (_scene is null || _selectedObjectProvider is null) return;
        var selected = _selectedObjectProvider();
        if (selected < 0 || selected >= _scene.ObjectCount)
        {
            ModernMessageDialog.Show(this, UiLocalization.T("Select an object on the stage first."), UiLocalization.T("Vault"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var shape = _scene.ShapeKind.Length > selected ? _scene.ShapeKind[selected] : ShapeKind.Rectangle;
        var layer = _scene.ObjectLayer.Length > selected ? _scene.ObjectLayer[selected] : 0;
        var color = Color.FromArgb(_scene.Argb[selected]);
        var payload = string.Join(Environment.NewLine, new[]
        {
            $"Object: {selected}",
            $"Kind: {shape}",
            $"Layer: {layer}",
            $"Center: {_scene.X[selected]:0.##}, {_scene.Y[selected]:0.##}",
            $"Size: {_scene.Width[selected]:0.##} x {_scene.Height[selected]:0.##} vu",
            $"Stroke: {VectorUnits.UnitsToStrokePoints(_scene.Stroke[selected]):0.##} pt / {_scene.Stroke[selected]:0.##} vu",
            $"Color: #{color.ToArgb() & 0x00FFFFFF:X6}"
        });

        AddVaultItem(new VaultItem
        {
            Kind = "Object Snapshot",
            Name = $"{shape} #{selected}",
            Detail = $"Layer {layer}, {_scene.Width[selected]:0.#} x {_scene.Height[selected]:0.#} vu",
            Payload = payload
        });
    }

    private void AddNote()
    {
        if (!PromptDialog.TryAsk(this, "Vault Note", "Note text", out var note)) return;
        AddVaultItem(new VaultItem
        {
            Kind = "Note",
            Name = note.Length > 32 ? note[..32] : note,
            Detail = note,
            Payload = note
        });
    }

    private void AddFileReference()
    {
        using var dialog = new OpenFileDialog
        {
            Title = UiLocalization.T("Add file reference to Vault"),
            Filter = $"{UiLocalization.T("All files")} (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        AddVaultItem(new VaultItem
        {
            Kind = "File Reference",
            Name = Path.GetFileName(dialog.FileName),
            Detail = dialog.FileName,
            Payload = dialog.FileName
        });
    }

    private void RemoveSelectedVaultItem()
    {
        var row = SelectedVaultRow();
        if (row is null || row.IsProjectObject) return;
        HidePreview(clearContent: true);
        _vaultItems.RemoveAll(candidate => candidate.Id == row.Item.Id);
        SaveVault();
        RefreshVault();
    }

    private void OpenSelectedVaultItem()
    {
        if (_activeSource == VaultSource.Project && _multiSelectedNodes.Count > 1)
        {
            PlaceSelectedStageAssets();
            return;
        }
        var row = SelectedVaultRow();
        if (row is null) return;

        if (row.BlockScene is { } scene && row.BlockChunk is { } chunk)
        {
            BlockChunkOpenRequested?.Invoke(scene, chunk);
            return;
        }

        if (row.ExternalSvgAsset is not null)
        {
            RaiseSelectedExternalSvgAssetRequest(
                ExternalSvgAssetUseRequested,
                requireAvailable: true);
            return;
        }

        if (row.ImageAsset is not null)
        {
            RaiseSelectedImageAssetRequest(
                ImageAssetPlaceRequested,
                requireAvailable: true);
            return;
        }

        if (row.DrawingObject is not null)
        {
            DrawingObjectOpenRequested?.Invoke(this, new DrawingObjectOpenRequestedEventArgs(row.DrawingObject.Id));
            return;
        }

        var item = row.Item;
        if (string.Equals(item.ReferenceKind, "DrawingObject", StringComparison.Ordinal))
        {
            ModernMessageDialog.Show(this, UiLocalization.T("This symbol is not available in the current project."), item.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (item.Kind == "File Reference" && File.Exists(item.Payload))
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = item.Payload,
                UseShellExecute = true
            });
            return;
        }

        ModernMessageDialog.Show(this, UiLocalization.T(item.Payload.Length > 0 ? item.Payload : item.Detail), item.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void AddVaultItem(VaultItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.ReferenceKind)
            && !string.IsNullOrWhiteSpace(item.ReferenceId)
            && _vaultItems.Any(candidate =>
                string.Equals(candidate.ReferenceKind, item.ReferenceKind, StringComparison.Ordinal)
                && string.Equals(candidate.ReferenceId, item.ReferenceId, StringComparison.Ordinal)))
        {
            return;
        }

        _vaultItems.Insert(0, item);
        SaveVault();
        RefreshVault();
    }

    private void RefreshVault()
    {
        HidePreview(clearContent: true);
        RefreshProjectObjects();

        _vault.BeginUpdate();
        _vault.Items.Clear();
        foreach (var item in _vaultItems)
        {
            var drawingObject = ResolveDrawingObject(item.ReferenceKind, item.ReferenceId);
            var row = new ListViewItem(drawingObject?.Name ?? item.Name);
            row.SubItems.Add(item.Kind);
            row.Tag = new VaultRow(item, drawingObject, IsProjectObject: false);
            _vault.Items.Add(row);
        }

        if (_vault.Items.Count == 0) AddEmptyRow(_vault, "Vault is empty", "No stored items");
        _vault.EndUpdate();
        UpdateActionButtons();
    }

    private void RebuildProjectObjectRows(ProjectRowsFingerprint fingerprint)
    {
        ClearAssetThumbnails(clearImages: false);
        _assetSearchTimer.Stop();
        RefreshAssetTagFilterItems();
        var filtering = AssetFilterActive;
        var selectedKeys = _resetProjectTreeState ? null
            : _multiSelectedNodes.Select(NodeIdentity).ToHashSet(StringComparer.Ordinal);
        var anchorKey = !_resetProjectTreeState && _treeSelectionAnchor is { } anchor ? NodeIdentity(anchor) : "";
        var topKey = !_resetProjectTreeState && _projectObjects.TopNode is { } top ? NodeIdentity(top) : "";
        // Filtering reveals matching paths temporarily. Do not save automatically
        // expanded folders as the user's normal browsing state.
        var expandedFolderIds = _beforeFiltering?.ExpandedIds ?? (_resetProjectTreeState
            ? new HashSet<string>(StringComparer.Ordinal)
            : EnumerateProjectNodes().Where(node => node.Tag is VaultRow { Folder: not null }
                    or VaultRow { BlockScene: not null, BlockChunk: null })
                .Where(node => node.IsExpanded).Select(NodeIdentity).ToHashSet(StringComparer.Ordinal));
        if (filtering)
        {
            if (_beforeFiltering is null)
            {
                _beforeFiltering = (expandedFolderIds, topKey);
                topKey = "";
            }
        }
        else if (_beforeFiltering is { } previous)
        {
            topKey = previous.TopKey;
            _beforeFiltering = null;
        }

        SuspendLayout();
        _projectObjects.BeginUpdate();
        try
        {
            _syncingSelection = true;
            SetMultiSelection(null);
            _treeSelectionAnchor = null;
            _treeMouseSelectionActive = false;
            _projectObjects.Nodes.Clear();
            if (_project is not null)
            {
                AddProjectAssetTree(_project, expandedFolderIds);
                if (_activeAssetCategory == AssetCategory.BasicSymbols)
                    AddBlockChunkNodes(expandedFolderIds);
            }

            if (_projectObjects.Nodes.Count == 0)
            {
                var emptyText = filtering
                    ? "No matching assets"
                    : ActiveAssetCategoryEmptyText();
                _projectObjects.Nodes.Add(new TreeNode(emptyText) { ForeColor = Theme.Muted });
            }
            SynchronizeProjectObjectSelection();
            var restored = new List<TreeNode>();
            TreeNode? topNode = null;
            if (selectedKeys is { Count: > 0 } || topKey.Length != 0 || anchorKey.Length != 0)
            {
                foreach (var node in EnumerateProjectNodes())
                {
                    var key = NodeIdentity(node);
                    if (key.Length == 0) continue;
                    if (selectedKeys?.Contains(key) == true) restored.Add(node);
                    if (key == topKey) topNode = node;
                    if (key == anchorKey) _treeSelectionAnchor = node;
                }
            }
            if (restored.Count > 0) SetMultiSelection(restored);
            if (topNode is not null) _projectObjects.TopNode = topNode;
            _resetProjectTreeState = false;
            _projectRowsFingerprint = fingerprint;
            _projectRowsDirty = false;
        }
        finally
        {
            _syncingSelection = false;
            _projectObjects.EndUpdate();
            ResumeLayout(performLayout: false);
            Theme.RefreshTreeViewRowInteraction(_projectObjects);
        }
    }

    private void AddProjectAssetTree(VectorProject project, ISet<string> expandedIds)
    {
        // Group once per rebuild. Lookup preserves project order within each
        // folder and the index never outlives a move, rename or project change.
        var folders = project.AssetFolders.ToLookup(folder => folder.ParentFolderId, StringComparer.Ordinal);
        var filter = new AssetFilter(project.AssetTags, AssetSearchText, SelectedAssetTagFilterId);
        var images = _activeAssetCategory == AssetCategory.Images
            ? project.ImageAssets.ToLookup(asset => asset.AssetFolderId, StringComparer.Ordinal) : null;
        var svgs = _activeAssetCategory == AssetCategory.ExternalSvg
            ? project.ExternalSvgAssets.ToLookup(asset => asset.AssetFolderId, StringComparer.Ordinal) : null;
        var symbols = images is null && svgs is null
            ? project.DrawingObjects.Where(DrawingObjectMatchesActiveCategory)
                .ToLookup(asset => asset.AssetFolderId, StringComparer.Ordinal) : null;
        var tagOrder = project.AssetTags.Select((tag, index) => (tag.Id, index))
            .ToDictionary(entry => entry.Id, entry => entry.index, StringComparer.Ordinal);

        AddChildren("", _projectObjects.Nodes, includeAllSymbols: !filter.Active);

        void AddChildren(string parentId, TreeNodeCollection nodes, bool includeAllSymbols)
        {
            foreach (var folder in folders[parentId])
            {
                var nameMatches = filter.MatchesFolder(folder.Name);
                var includeContents = includeAllSymbols || (symbols is not null && nameMatches);
                var node = new TreeNode(folder.Name + "/")
                {
                    Tag = new VaultRow(new VaultItem { Kind = "Folder", Name = folder.Name,
                        Detail = "Project asset folder" }, null, false, Folder: folder)
                };
                AddChildren(folder.Id, node.Nodes, includeContents);
                if (!includeContents && !nameMatches && node.Nodes.Count == 0) continue;
                nodes.Add(node);
                if (filter.Active || expandedIds.Contains(folder.Id)) node.Expand();
            }

            if (images is not null) AddImageAssetNodes(nodes, images[parentId], filter);
            else if (svgs is not null) AddExternalSvgAssetNodes(nodes, svgs[parentId], filter);
            else if (symbols is not null)
            {
                foreach (var symbol in symbols[parentId])
                {
                    if (!includeAllSymbols && !filter.Matches(symbol.AssetTagIds,
                        symbol.Name, symbol.Kind, symbol.Detail)) continue;
                    var node = new TreeNode(symbol.Name)
                    {
                        Tag = new VaultRow(CreateSymbolVaultItem(symbol), symbol, IsProjectObject: true)
                    };
                    ApplyAssetTagNodeStyle(node, symbol, tagOrder, project.AssetTags);
                    nodes.Add(node);
                }
            }
        }
    }

    private bool ProjectAssetAvailabilityChanged()
    {
        if (_activeAssetCategory is not (AssetCategory.ExternalSvg or AssetCategory.Images)) return false;
        foreach (var node in EnumerateProjectNodes())
        {
            if (node.Tag is not VaultRow row) continue;
            if (row.ExternalSvgAsset is { } svg && row.ExternalSvgMissing != ExternalSvgAssetIsMissing(svg))
                return true;
            if (row.ImageAsset is { } image && row.ImageAssetMissing != ImageAssetIsMissing(image))
                return true;
        }
        return false;
    }

    private ProjectRowsFingerprint CreateProjectRowsFingerprint(out int thumbnailRevision)
    {
        thumbnailRevision = 0;
        if (_project is null) return default;
        var hash = new HashCode();
        var thumbnailHash = new HashCode();
        hash.Add(UiLocalization.CurrentLanguage);
        foreach (var scene in _project.Scenes)
        {
            if (scene.BlockGrid is not { } grid) continue;
            hash.Add(scene.Id, StringComparer.Ordinal);
            hash.Add(scene.Name, StringComparer.Ordinal);
            hash.Add(grid.Columns);
            hash.Add(grid.Rows);
            hash.Add(grid.SectionDepth);
        }
        foreach (var drawingObject in _project.DrawingObjects)
        {
            thumbnailHash.Add(drawingObject.Scene.GeometryRevision);
            thumbnailHash.Add(drawingObject.Scene.SummaryRevision);
            thumbnailHash.Add(drawingObject.Scene.ActiveContentRevision);
            hash.Add(drawingObject.Id, StringComparer.Ordinal);
            hash.Add(drawingObject.Name, StringComparer.Ordinal);
            hash.Add(drawingObject.Kind, StringComparer.Ordinal);
            hash.Add(drawingObject.Detail, StringComparer.Ordinal);
            hash.Add(drawingObject.Scene.ObjectCount);
            hash.Add(drawingObject.Scene.LayerCount);
            hash.Add(drawingObject.Instances.Count);
            hash.Add(drawingObject.AssetFolderId, StringComparer.Ordinal);
            foreach (var tagId in drawingObject.AssetTagIds) hash.Add(tagId, StringComparer.Ordinal);
        }

        foreach (var tag in _project.AssetTags)
        {
            hash.Add(tag.Id, StringComparer.Ordinal);
            hash.Add(tag.Name, StringComparer.Ordinal);
            hash.Add(tag.ColorArgb);
        }

        foreach (var folder in _project.AssetFolders)
        {
            hash.Add(folder.Id, StringComparer.Ordinal);
            hash.Add(folder.Name, StringComparer.Ordinal);
            hash.Add(folder.ParentFolderId, StringComparer.Ordinal);
        }

        foreach (var externalSvgAsset in _project.ExternalSvgAssets)
        {
            hash.Add(externalSvgAsset.AssetFolderId, StringComparer.Ordinal);
            foreach (var id in externalSvgAsset.AssetTagIds) hash.Add(id, StringComparer.Ordinal);
            hash.Add(externalSvgAsset.Id, StringComparer.Ordinal);
            hash.Add(externalSvgAsset.Name, StringComparer.Ordinal);
            hash.Add(externalSvgAsset.SourcePath, StringComparer.Ordinal);
            hash.Add(externalSvgAsset.ProjectRelativePath, StringComparer.Ordinal);
            hash.Add(externalSvgAsset.LastKnownSha256, StringComparer.Ordinal);
            hash.Add(externalSvgAsset.CreatedAt);
        }

        foreach (var imageAsset in _project.ImageAssets)
        {
            hash.Add(imageAsset.AssetFolderId, StringComparer.Ordinal);
            foreach (var id in imageAsset.AssetTagIds) hash.Add(id, StringComparer.Ordinal);
            hash.Add(imageAsset.Id, StringComparer.Ordinal);
            hash.Add(imageAsset.Name, StringComparer.Ordinal);
            hash.Add(imageAsset.SourcePath, StringComparer.Ordinal);
            hash.Add(imageAsset.ProjectRelativePath, StringComparer.Ordinal);
            hash.Add(imageAsset.Sha256, StringComparer.Ordinal);
            hash.Add(imageAsset.PixelWidth);
            hash.Add(imageAsset.PixelHeight);
            hash.Add(imageAsset.ImportSettings);
            hash.Add(imageAsset.CreatedAt);
        }

        thumbnailRevision = thumbnailHash.ToHashCode();
        return new ProjectRowsFingerprint(
            _project.DrawingObjects.Count,
            _project.AssetFolders.Count,
            _project.ExternalSvgAssets.Count,
            _project.ImageAssets.Count,
            hash.ToHashCode());
    }

    private void SynchronizeProjectObjectSelection()
    {
        if (_projectObjects.Nodes.Count == 0) return;
        var previousSync = _syncingSelection;
        _syncingSelection = true;
        try
        {
            TreeNode? selectedNode = null;
            var preferredDrawingObjectId = _selectedProjectDrawingObjectId.Length > 0
                ? _selectedProjectDrawingObjectId
                : _activeDrawingObjectId;
            foreach (var node in EnumerateProjectNodes())
            {
                if (_activeAssetCategory == AssetCategory.ExternalSvg
                    && node.Tag is VaultRow { ExternalSvgAsset: { } externalSvgAsset }
                    && string.Equals(externalSvgAsset.Id, _selectedExternalSvgAssetId, StringComparison.Ordinal))
                {
                    selectedNode = node;
                    break;
                }
                if (_activeAssetCategory == AssetCategory.Images
                    && node.Tag is VaultRow { ImageAsset: { } imageAsset }
                    && string.Equals(imageAsset.Id, _selectedImageAssetId, StringComparison.Ordinal))
                {
                    selectedNode = node;
                    break;
                }
                if (_selectedAssetFolderId.Length > 0
                    && node.Tag is VaultRow { Folder: { } folder }
                    && string.Equals(folder.Id, _selectedAssetFolderId, StringComparison.Ordinal))
                {
                    selectedNode = node;
                    break;
                }
                if (_selectedAssetFolderId.Length == 0
                    && node.Tag is VaultRow { DrawingObject: { } drawingObject }
                    && string.Equals(drawingObject.Id, preferredDrawingObjectId, StringComparison.Ordinal))
                {
                    selectedNode = node;
                    break;
                }
            }
            if (!ReferenceEquals(_projectObjects.SelectedNode, selectedNode))
                _projectObjects.SelectedNode = selectedNode;
        }
        finally
        {
            _syncingSelection = previousSync;
        }
    }

    private IEnumerable<TreeNode> EnumerateProjectNodes()
    {
        foreach (TreeNode root in _projectObjects.Nodes)
        {
            foreach (var node in EnumerateProjectNodes(root)) yield return node;
        }
    }

    private static IEnumerable<TreeNode> EnumerateProjectNodes(TreeNode node)
    {
        yield return node;
        foreach (TreeNode child in node.Nodes)
        {
            foreach (var descendant in EnumerateProjectNodes(child)) yield return descendant;
        }
    }

    private static VaultItem CreateSymbolVaultItem(DrawingObjectDefinition symbol) => new()
    {
        Kind = "Symbol",
        Name = symbol.Name,
        Detail = $"{symbol.Scene.ObjectCount} objects, {symbol.Scene.LayerCount} layers, "
            + $"{symbol.Instances.Count} nested instances",
        Payload = string.Join(Environment.NewLine,
            $"DrawingObjectId: {symbol.Id}",
            $"Name: {symbol.Name}",
            $"Kind: {symbol.Kind}",
            $"CreatedAt: {symbol.CreatedAt:O}",
            symbol.Detail),
        ReferenceKind = "DrawingObject",
        ReferenceId = symbol.Id
    };

    private static void AddEmptyRow(ListView list, string name, string detail)
    {
        var row = new ListViewItem(name) { ForeColor = Theme.Muted };
        row.SubItems.Add(detail);
        list.Items.Add(row);
    }

    private DrawingObjectDefinition? ResolveDrawingObject(string referenceKind, string referenceId)
    {
        if (_project is null
            || !string.Equals(referenceKind, "DrawingObject", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(referenceId))
        {
            return null;
        }

        return _project.DrawingObjects.FirstOrDefault(item => string.Equals(item.Id, referenceId, StringComparison.Ordinal));
    }

    private void UpdateVaultSummary()
    {
        _vaultSummary.Text = ActiveAssetCategoryCount().ToString();
        UpdateAssetFooter();
    }

    private void VaultSelectionChanged(ListView source)
    {
        if (_syncingSelection) return;
        _syncingSelection = true;
        try
        {
            if (source.SelectedItems.Count > 0)
            {
                _projectObjects.SelectedNode = null;
                var other = ReferenceEquals(source, _vault) ? _library : _vault;
                other.SelectedItems.Clear();
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        UpdateActionButtons();
    }

    private void ProjectTreeAfterSelect(TreeViewEventArgs e)
    {
        if (_applyingTreeSelection || _syncingSelection) return;
        // Native TreeView selection can precede the managed MouseDown event.
        if (e.Action == TreeViewAction.ByMouse) return;
        // A mouse selection is finalized on mouse-up so Ctrl/Shift intent is not lost.
        if (_treeMouseSelectionActive) return;
        if (e.Action == TreeViewAction.ByKeyboard && (ModifierKeys & Keys.Shift) != 0)
        {
            ApplyProjectTreeClickSelection(e.Node, ModifierKeys);
            return;
        }
        // Keyboard navigation and programmatic selection collapse back to a single row.
        var node = _projectObjects.SelectedNode;
        SetMultiSelection(node is null || node.Tag is not VaultRow ? null : [node]);
        _treeSelectionAnchor = node;
        ProjectTreeSelectionChanged();
    }

    private void ProjectTreeSelectionMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
        _treeMouseSelectionActive = true;
    }

    private void ProjectTreeSelectionMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_treeMouseSelectionActive) return;
        _treeMouseSelectionActive = false;
        var node = _projectObjects.GetNodeAt(e.X, e.Y);
        if (node is not null && Theme.IsTreeExpandGlyphHit(_projectObjects, node, e.Location)) return;
        ApplyProjectTreeClickSelection(node, ModifierKeys);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _assetSearchBox.ContainsFocus && _assetSearchBox.Text.Length > 0)
        {
            _assetSearchBox.Text = "";
            _assetSearchTimer.Stop();
            _projectRowsDirty = true;
            RefreshProjectObjects();
            return true;
        }
        if (_projectObjects.Focused)
        {
            if (keyData == Keys.F2) { RaiseSelectedProjectRenameRequest(); return true; }
            if (keyData == Keys.Delete) { RequestSelectedDeletion(); return true; }
            if (keyData == (Keys.Control | Keys.A))
            {
                var visible = new List<TreeNode>();
                CollectVisibleAssetNodes(_projectObjects.Nodes, visible);
                SetMultiSelection(visible);
                SetProjectTreeSelectedNode(_projectObjects.SelectedNode ?? visible.FirstOrDefault());
                _treeSelectionAnchor ??= _projectObjects.SelectedNode;
                ProjectTreeSelectionChanged();
                HidePreview();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                if (_projectObjects.SelectedNode is { Tag: VaultRow { Folder: not null }
                    or VaultRow { BlockScene: not null, BlockChunk: null } } folder)
                    folder.Toggle();
                else OpenSelectedVaultItem();
                HidePreview();
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static string NodeIdentity(TreeNode node) => node.Tag is VaultRow row
        ? row.DrawingObject?.Id ?? row.ImageAsset?.Id ?? row.ExternalSvgAsset?.Id ?? row.Folder?.Id
            ?? (row.BlockScene is { } scene ? $"mc:{scene.Id}:{row.BlockChunkSlab}:{row.BlockChunk}" : "")
        : "";

    private void ApplyProjectTreeClickSelection(TreeNode? node, Keys modifiers)
    {
        if (_syncingSelection) return;
        if (node is not null && node.Tag is not VaultRow) node = null;
        if (node is null)
        {
            if ((modifiers & (Keys.Control | Keys.Alt)) == 0)
            {
                SetMultiSelection(null);
                SetProjectTreeSelectedNode(null);
                ProjectTreeSelectionChanged();
            }
            return;
        }

        var ctrl = (modifiers & Keys.Control) == Keys.Control;
        var shift = (modifiers & Keys.Shift) == Keys.Shift;
        HashSet<TreeNode> next;
        if ((modifiers & Keys.Alt) != 0)
        {
            next = new HashSet<TreeNode>(_multiSelectedNodes);
            if (shift && _treeSelectionAnchor is not null)
                next.ExceptWith(SelectProjectTreeRange(_treeSelectionAnchor, node));
            else next.Remove(node);
        }
        else if (shift && _treeSelectionAnchor is not null)
        {
            next = SelectProjectTreeRange(_treeSelectionAnchor, node);
            if (ctrl) next.UnionWith(_multiSelectedNodes);
        }
        else if (ctrl)
        {
            next = new HashSet<TreeNode>(_multiSelectedNodes);
            if (!next.Add(node)) next.Remove(node);
            _treeSelectionAnchor = node;
        }
        else
        {
            next = new HashSet<TreeNode> { node };
            _treeSelectionAnchor = node;
        }

        SetMultiSelection(next);
        // Keep the focused row inside the selection so single-item actions still have a target.
        SetProjectTreeSelectedNode(next.Contains(node) ? node : next.FirstOrDefault());
        ProjectTreeSelectionChanged();
    }

    private HashSet<TreeNode> SelectProjectTreeRange(TreeNode anchor, TreeNode node)
    {
        var visible = new List<TreeNode>();
        CollectVisibleAssetNodes(_projectObjects.Nodes, visible);
        var start = visible.IndexOf(anchor);
        var end = visible.IndexOf(node);
        var range = new HashSet<TreeNode>();
        if (start < 0 || end < 0)
        {
            range.Add(node);
            return range;
        }

        if (start > end) (start, end) = (end, start);
        for (var index = start; index <= end; index++) range.Add(visible[index]);
        return range;
    }

    private static void CollectVisibleAssetNodes(TreeNodeCollection nodes, List<TreeNode> target)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.Tag is VaultRow) target.Add(node);
            if (node.IsExpanded) CollectVisibleAssetNodes(node.Nodes, target);
        }
    }

    private void SetMultiSelection(IEnumerable<TreeNode>? nodes)
    {
        _multiSelectedNodes.Clear();
        if (nodes is not null) _multiSelectedNodes.UnionWith(nodes);
        Theme.SetTreeViewMultiSelection(_projectObjects, _multiSelectedNodes);
    }

    private void SetProjectTreeSelectedNode(TreeNode? node)
    {
        if (ReferenceEquals(_projectObjects.SelectedNode, node)) return;
        _applyingTreeSelection = true;
        try
        {
            _projectObjects.SelectedNode = node;
        }
        finally
        {
            _applyingTreeSelection = false;
        }
    }

    private void ProjectTreeSelectionChanged()
    {
        if (_syncingSelection) return;
        var row = SelectedProjectRow();
        _selectedAssetFolderId = row?.Folder?.Id ?? "";
        if (_activeAssetCategory == AssetCategory.ExternalSvg)
        {
            _selectedExternalSvgAssetId = row?.ExternalSvgAsset?.Id ?? "";
            UpdateActionButtons();
            return;
        }
        if (_activeAssetCategory == AssetCategory.Images)
        {
            _selectedImageAssetId = row?.ImageAsset?.Id ?? "";
            UpdateActionButtons();
            return;
        }
        _selectedAssetFolderId = row?.Folder?.Id ?? "";
        _selectedProjectDrawingObjectId = row?.DrawingObject?.Id ?? "";
        UpdateActionButtons();
    }

    private VaultRow? SelectedVaultRow()
    {
        return _activeSource switch
        {
            VaultSource.Project => SelectedProjectRow(),
            VaultSource.Stored when _vault.SelectedItems.Count > 0 && _vault.SelectedItems[0].Tag is VaultRow vaultRow => vaultRow,
            _ => null
        };
    }

    private void UpdateActionButtons()
    {
        var row = SelectedVaultRow();
        var projectSelected = row is { DrawingObject: not null, IsProjectObject: true };
        var externalSvgAvailable = ExternalSvgRowCanBeUsed(row);
        var imageAvailable = ImageRowCanBeUsed(row);
        SetActionState(_openButton, visible: true, enabled: projectSelected || externalSvgAvailable || imageAvailable || row?.BlockChunk is not null);
        UpdateAssetTagActions(projectSelected || row?.ImageAsset is not null || row?.ExternalSvgAsset is not null);
    }

    private static void SetActionState(Button? button, bool visible, bool enabled)
    {
        if (button is null) return;
        button.Visible = visible;
        button.Enabled = enabled;
    }

    private void UpdateHoverTarget(ListView list, Point location)
    {
        var index = list.GetItemAt(location.X, location.Y)?.Index ?? -1;
        if (ReferenceEquals(_hoverList, list) && _hoverIndex == index) return;

        _hoverTimer.Stop();
        _hoverList = list;
        _hoverIndex = index;
        if (index < 0 || index >= list.Items.Count || list.Items[index].Tag is not VaultRow)
        {
            HidePreview();
            return;
        }

        _hoverTimer.Start();
    }

    private void UpdateProjectHoverTarget(Point location)
    {
        var node = _projectObjects.GetNodeAt(location);
        if (ReferenceEquals(_hoverProjectNode, node)) return;

        _hoverTimer.Stop();
        _hoverList = null;
        _hoverIndex = -1;
        _hoverProjectNode = node?.Tag is VaultRow { DrawingObject: not null }
            || node?.Tag is VaultRow { ImageAsset: not null, ImageAssetMissing: false }
                ? node
                : null;
        if (_hoverProjectNode is null)
        {
            HidePreview();
            return;
        }
        _hoverTimer.Start();
    }

    private void ShowPendingPreview()
    {
        _hoverTimer.Stop();
        if (_hoverProjectNode is { TreeView: not null } projectNode
            && projectNode.Tag is VaultRow { DrawingObject: { } drawingObject }
            && ReferenceEquals(_projectObjects.GetNodeAt(_projectObjects.PointToClient(Cursor.Position)), projectNode)
            && _project is not null)
        {
            _preview ??= new VaultPreviewForm();
            var projectFrame = Math.Max(0, _frameProvider?.Invoke() ?? drawingObject.Scene.EditFrame);
            _preview.ShowDrawingObject(drawingObject, _project, projectFrame);
            _preview.ShowAt(FindForm(), PreviewAnchor(_projectObjects, projectNode.Bounds));
            return;
        }

        if (_hoverProjectNode is { TreeView: not null } imageNode
            && imageNode.Tag is VaultRow { ImageAsset: { } imageAsset }
            && ReferenceEquals(_projectObjects.GetNodeAt(_projectObjects.PointToClient(Cursor.Position)), imageNode))
        {
            _preview ??= new VaultPreviewForm();
            BitmapImageRaster? raster = null;
            try
            {
                raster = _imageAssetPreviewProvider?.Invoke(imageAsset);
            }
            catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
            {
                // A broken or unreadable image must not take down the workbench; the
                // preview falls back to the "Image unavailable" state.
                raster = null;
            }
            _preview.ShowImageAsset(imageAsset, raster);
            _preview.ShowAt(FindForm(), PreviewAnchor(_projectObjects, imageNode.Bounds));
            return;
        }

        var list = _hoverList;
        var index = _hoverIndex;
        if (list is null || list.IsDisposed || index < 0 || index >= list.Items.Count) return;
        var pointer = list.PointToClient(Cursor.Position);
        if (list.GetItemAt(pointer.X, pointer.Y)?.Index != index || list.Items[index].Tag is not VaultRow row) return;

        _preview ??= new VaultPreviewForm();
        var frame = Math.Max(0, _frameProvider?.Invoke() ?? row.DrawingObject?.Scene.EditFrame ?? 0);
        if (row.DrawingObject is not null && _project is not null)
        {
            _preview.ShowDrawingObject(row.DrawingObject, _project, frame);
        }
        else
        {
            _preview.ShowVaultItem(row.Item);
        }

        var itemBounds = list.GetItemRect(index);
        _preview.ShowAt(FindForm(), PreviewAnchor(list, itemBounds));
    }

    private static Rectangle PreviewAnchor(Control source, Rectangle rowBounds)
    {
        return ExpandPreviewAnchor(
            source.RectangleToScreen(source.ClientRectangle),
            source.RectangleToScreen(rowBounds));
    }

    private void HidePreview(bool clearContent = false)
    {
        _hoverTimer.Stop();
        _hoverList = null;
        _hoverIndex = -1;
        _hoverProjectNode = null;
        if (_preview is null) return;
        _preview.Hide();
        if (clearContent) _preview.ClearContent();
    }

    private void LoadVault()
    {
        _vaultItems.Clear();
        var path = VaultPath();
        if (!File.Exists(path)) return;
        try
        {
            var items = JsonSerializer.Deserialize<List<VaultItem>>(File.ReadAllText(path));
            if (items is not null) _vaultItems.AddRange(items);
        }
        catch
        {
            _vaultItems.Add(new VaultItem
            {
                Kind = "System",
                Name = "Vault load failed",
                Detail = "The vault file could not be parsed.",
                Payload = path
            });
        }
    }

    private void SaveVault()
    {
        var path = VaultPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(_vaultItems, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    private static string VaultPath() => Path.Combine(Directory.GetCurrentDirectory(), "data", "vault.json");

    private sealed class VaultPreviewForm : Form
    {
        private const int PreviewWidth = 382;
        private const int PreviewHeight = 314;
        private const int WsExToolWindow = 0x00000080;
        private const int WsExNoActivate = 0x08000000;

        private readonly VectorScene _emptyScene = new();
        private readonly VectorScene _underlayScene = new();
        private readonly StageControl _stage;
        private readonly System.Windows.Forms.Timer _playbackTimer = new();
        private readonly Label _emptyState = new();
        private readonly Label _title = new();
        private readonly Label _kind = new();
        private readonly Label _metadata = new();
        private readonly Label _detail = new();
        private readonly PreviewPictureBox _imagePreview = new();
        private VectorScene? _contentScene;
        private VectorScene? _contentUnderlay;
        private int _contentFrame;
        private DrawingObjectDefinition? _drawingObject;
        private VectorProject? _project;
        private bool _hasFittedContent;
        private int _playbackStartFrame;
        private decimal _playbackFps = 30m;
        private long _playbackStartedAt;

        public VaultPreviewForm()
        {
            _emptyScene.CreateEmpty();
            _underlayScene.CreateEmpty();
            _stage = new StageControl(_emptyScene) { Dock = DockStyle.Fill, TabStop = false };
            _playbackTimer.Tick += (_, _) => AdvancePlayback();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(PreviewWidth, PreviewHeight);
            BackColor = Theme.BorderHover;
            Padding = new Padding(1);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Stage,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                ColumnCount = 1,
                RowCount = 2
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
            Controls.Add(root);

            var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Stage, Margin = Padding.Empty };
            root.Controls.Add(content, 0, 0);

            var footer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.PanelStrong,
                Padding = new Padding(12, 7, 12, 7),
                Margin = Padding.Empty,
                ColumnCount = 1,
                RowCount = 4
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(footer, 0, 1);

            ConfigurePreviewLabel(_title, Theme.Text, Theme.UiFont(Theme.InspectorTitleFontSize));
            ConfigurePreviewLabel(_kind, Theme.PanelSecondaryText, Theme.UiFont(Theme.InspectorLabelFontSize));
            ConfigurePreviewLabel(_metadata, Theme.PanelSecondaryText, Theme.UiFont(Theme.InspectorLabelFontSize));
            ConfigurePreviewLabel(_detail, Theme.PanelSecondaryText, Theme.UiFont(Theme.InspectorLabelFontSize));
            footer.Controls.Add(_title, 0, 0);
            footer.Controls.Add(_kind, 0, 1);
            footer.Controls.Add(_metadata, 0, 2);
            footer.Controls.Add(_detail, 0, 3);

            _emptyState.Dock = DockStyle.Fill;
            _emptyState.BackColor = Theme.Stage;
            _emptyState.ForeColor = Theme.Muted;
            _emptyState.Font = Theme.UiFont();
            _emptyState.TextAlign = ContentAlignment.MiddleCenter;
            _emptyState.AutoEllipsis = true;
            content.Controls.Add(_stage);
            content.Controls.Add(_imagePreview);
            _imagePreview.Dock = DockStyle.Fill;
            _imagePreview.BackColor = Theme.Stage;
            _imagePreview.Visible = false;
            _imagePreview.SizeMode = PictureBoxSizeMode.Zoom;
            content.Controls.Add(_emptyState);
            // Controls.Add appends behind the controls already present, so the stage (added
            // first, docked fill, opaque) sits in front of the preview and hid the decoded
            // image entirely. Restate the intended stacking: stage at the back, decoded
            // preview above it, empty-state message on top.
            _imagePreview.BringToFront();
            _emptyState.BringToFront();
            UiLocalization.Watch(this);
        }

        protected override bool ShowWithoutActivation => true;

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) StopPlayback();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) StopPlayback();
            base.Dispose(disposing);
            if (disposing) _playbackTimer.Dispose();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= WsExToolWindow | WsExNoActivate;
                return parameters;
            }
        }

        public void ShowDrawingObject(DrawingObjectDefinition drawingObject, VectorProject project, int frame)
        {
            StopPlayback();
            HideImagePreview();
            frame = Math.Clamp(frame, 0, Math.Max(0, drawingObject.FrameCount - 1));
            _drawingObject = drawingObject;
            _project = project;
            _hasFittedContent = false;
            _stage.BindScene(drawingObject.Scene);
            _contentScene = drawingObject.Scene;
            _contentUnderlay = _underlayScene;
            UiLocalization.SetDataText(_title, drawingObject.Name);
            _kind.Text = $"{UiLocalization.T("Kind:")} {UiLocalization.T(drawingObject.Kind.ToString())}";
            _detail.Text = string.IsNullOrWhiteSpace(drawingObject.Detail)
                ? $"{UiLocalization.T("Created")} {drawingObject.CreatedAt:g}"
                : drawingObject.Detail;
            RenderDrawingObjectFrame(frame);
        }

        public void ShowImageAsset(ImageAssetDefinition asset, BitmapImageRaster? raster)
        {
            StopPlayback();
            _drawingObject = null;
            _project = null;
            _hasFittedContent = false;
            _stage.BindScene(_emptyScene);
            _stage.Frame = 0;
            _stage.BindUnderlayScene(null);
            _contentScene = null;
            _contentUnderlay = null;
            _contentFrame = 0;
            // Pixel-art assets must scale with nearest-neighbor in the popup preview too,
            // matching the in-library thumbnails.
            _imagePreview.PointFilter = asset.ImportSettings.FilterMode == ImageFilterMode.Point;
            ShowImagePreview(raster?.Pixels, raster?.PixelWidth ?? 0, raster?.PixelHeight ?? 0, raster?.Stride ?? 0);
            _emptyState.Text = raster is null
                ? UiLocalization.T("Image unavailable")
                : UiLocalization.T("No visual preview");
            _emptyState.Visible = raster is null;
            UiLocalization.SetDataText(_title, asset.Name);
            _kind.Text =
                $"{UiLocalization.T("Image")}  |  {UiLocalization.T(asset.ImportSettings.FilterMode.ToString())}";
            _metadata.Text =
                $"{asset.PixelWidth} x {asset.PixelHeight} {UiLocalization.T("px")}  |  "
                + $"{asset.ImportSettings.PixelsPerUnit:0.##} {UiLocalization.T("PPU")}";
            _detail.Text = SingleLine(
                asset.ImportSettings.IsValid
                    ? $"{UiLocalization.T(asset.ImportSettings.Compression.ToString())}  |  {asset.ProjectRelativePath}"
                    : asset.ProjectRelativePath);
        }

        /// <summary>
        /// Renders the decoded premultiplied BGRA buffer into a preview bitmap. The buffer
        /// belongs to the raster cache, so it is copied into a 32bppArgb bitmap the
        /// PictureBox owns and disposes with the previous preview.
        /// </summary>
        private void ShowImagePreview(byte[]? pixels, int pixelWidth, int pixelHeight, int stride)
        {
            var previous = _imagePreview.Image;
            _imagePreview.Image = null;
            previous?.Dispose();
            if (pixels is null || pixelWidth <= 0 || pixelHeight <= 0 || stride < pixelWidth * 4)
            {
                _imagePreview.Visible = false;
                return;
            }

            try
            {
                var bitmap = new Bitmap(pixelWidth, pixelHeight, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                var data = bitmap.LockBits(
                    new Rectangle(0, 0, pixelWidth, pixelHeight),
                    System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    for (var row = 0; row < pixelHeight; row++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(
                            pixels,
                            row * stride,
                            data.Scan0 + row * data.Stride,
                            pixelWidth * 4);
                    }
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                _imagePreview.Image = bitmap;
                _imagePreview.Visible = true;
            }
            catch (Exception exception) when (exception is ArgumentException
                or System.Runtime.InteropServices.ExternalException)
            {
                _imagePreview.Visible = false;
            }
        }

        private void HideImagePreview()
        {
            var previous = _imagePreview.Image;
            _imagePreview.Image = null;
            previous?.Dispose();
            _imagePreview.Visible = false;
        }

        /// <summary>PictureBox that can scale pixel-art previews with nearest-neighbor
        /// sampling; smooth images keep the default interpolation untouched.</summary>
        private sealed class PreviewPictureBox : PictureBox
        {
            private bool _pointFilter;

            public bool PointFilter
            {
                get => _pointFilter;
                set
                {
                    if (_pointFilter == value) return;
                    _pointFilter = value;
                    Invalidate();
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (_pointFilter)
                {
                    e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                    e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                }
                base.OnPaint(e);
            }
        }

        public void ShowVaultItem(VaultItem item)
        {
            StopPlayback();
            HideImagePreview();
            _drawingObject = null;
            _project = null;
            _hasFittedContent = false;
            _stage.BindScene(_emptyScene);
            _stage.Frame = 0;
            _stage.BindUnderlayScene(null);
            _stage.ResetDefaultView();
            _contentScene = null;
            _contentUnderlay = null;
            _contentFrame = 0;
            _emptyState.Text = string.Equals(item.ReferenceKind, "DrawingObject", StringComparison.Ordinal)
                ? UiLocalization.T("Symbol unavailable")
                : UiLocalization.T("No visual preview");
            _emptyState.Visible = true;
            UiLocalization.SetDataText(_title, item.Name);
            _kind.Text = UiLocalization.TranslateKnownText(item.Kind);
            _metadata.Text = $"{UiLocalization.T("Stored")} {item.CreatedAt:g}";
            _detail.Text = SingleLine(item.Detail.Length > 0 ? item.Detail : item.Payload);
        }

        public void ClearContent()
        {
            StopPlayback();
            HideImagePreview();
            _drawingObject = null;
            _project = null;
            _hasFittedContent = false;
            _underlayScene.CreateEmpty();
            _stage.BindScene(_emptyScene);
            _stage.Frame = 0;
            _stage.BindUnderlayScene(null);
            _contentScene = null;
            _contentUnderlay = null;
            _contentFrame = 0;
            _emptyState.Text = "No preview";
            _emptyState.Visible = true;
            UiLocalization.SetDataText(_title, "");
            _kind.Text = "";
            _metadata.Text = "";
            _detail.Text = "";
        }

        public void ShowAt(IWin32Window? owner, Rectangle anchor)
        {
            var workingArea = Screen.FromRectangle(anchor).WorkingArea;
            var x = anchor.Right + 10;
            if (x + Width > workingArea.Right) x = anchor.Left - Width - 10;
            x = Math.Clamp(x, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - Width));
            var y = Math.Clamp(anchor.Top, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - Height));
            Location = new Point(x, y);

            if (!Visible) PerformLayout();
            FitContent();
            if (!Visible)
            {
                if (owner is null) Show();
                else Show(owner);
            }

            FitContent();
            Invalidate(true);
            StartPlayback();
        }

        private void StartPlayback()
        {
            if (_drawingObject is null || _project is null || _drawingObject.FrameCount <= 1) return;

            _playbackStartFrame = _contentFrame;
            _playbackFps = Math.Clamp(_project.PlaybackFps, 1m, 120m);
            _playbackStartedAt = Stopwatch.GetTimestamp();
            _playbackTimer.Interval = PreviewTimerIntervalMilliseconds(_playbackFps);
            _playbackTimer.Start();
        }

        private void StopPlayback()
        {
            _playbackTimer.Stop();
            _playbackStartedAt = 0;
        }

        private void AdvancePlayback()
        {
            if (!Visible || _drawingObject is null || _project is null || _drawingObject.FrameCount <= 1)
            {
                StopPlayback();
                return;
            }

            var now = Stopwatch.GetTimestamp();
            var fps = Math.Clamp(_project.PlaybackFps, 1m, 120m);
            if (_playbackStartedAt == 0 || fps != _playbackFps)
            {
                _playbackStartFrame = _contentFrame;
                _playbackFps = fps;
                _playbackStartedAt = now;
                _playbackTimer.Interval = PreviewTimerIntervalMilliseconds(fps);
                return;
            }

            var frame = ResolvePreviewFrame(
                _playbackStartFrame,
                _drawingObject.FrameCount,
                fps,
                Stopwatch.GetElapsedTime(_playbackStartedAt, now));
            if (frame != _contentFrame) RenderDrawingObjectFrame(frame);
        }

        private void RenderDrawingObjectFrame(int frame)
        {
            if (_drawingObject is null || _project is null) return;

            frame = Math.Clamp(frame, 0, Math.Max(0, _drawingObject.FrameCount - 1));
            _underlayScene.CreateEmpty();
            try
            {
                SceneCompositionBuilder.BuildDrawingObjectChildren(
                    _underlayScene,
                    _drawingObject,
                    _project.DrawingObjects,
                    frame,
                    _project.PlaybackFps);
            }
            catch (Exception ex)
            {
                _underlayScene.CreateEmpty();
                AppLog.Error("Vault symbol preview composition failed", ex);
            }

            _stage.Frame = frame;
            _stage.BindUnderlayScene(_underlayScene);
            _contentFrame = frame;

            var objectCount = _drawingObject.Scene.ObjectCount + _underlayScene.ObjectCount;
            var activeObjectCount = CountActiveObjects(_drawingObject.Scene, frame)
                + CountActiveObjects(_underlayScene, frame);
            _emptyState.Text = objectCount == 0
                ? UiLocalization.T("Empty symbol")
                : UiLocalization.T("No content at this frame");
            _emptyState.Visible = activeObjectCount == 0;
            _metadata.Text =
                $"{activeObjectCount}/{objectCount} {UiLocalization.T("visible")} | "
                + $"{_drawingObject.Scene.LayerCount} {UiLocalization.T("layers")} | "
                + $"{_drawingObject.Instances.Count} {UiLocalization.T("nested")} | "
                + $"{UiLocalization.T("frame")} {frame + 1}/{_drawingObject.FrameCount}";
            if (Visible && !_hasFittedContent && activeObjectCount > 0) FitContent();
        }

        private void FitContent()
        {
            if (_contentScene is null || _stage.Width <= 0 || _stage.Height <= 0) return;
            var hasBounds = false;
            var bounds = RectangleF.Empty;
            if (_drawingObject is { FrameCount: > 1 }
                && ReferenceEquals(_contentScene, _drawingObject.Scene))
            {
                IncludeAllFrameSceneBounds(_contentScene, ref hasBounds, ref bounds);
            }
            else
            {
                IncludeSceneBounds(_contentScene, _contentFrame, ref hasBounds, ref bounds);
            }
            if (_contentUnderlay is not null) IncludeSceneBounds(_contentUnderlay, _contentFrame, ref hasBounds, ref bounds);
            if (!hasBounds)
            {
                _hasFittedContent = false;
                _stage.ResetDefaultView();
                return;
            }

            var aspect = _stage.Width / (float)Math.Max(1, _stage.Height);
            var visibleWidth = Math.Max(bounds.Width, bounds.Height * aspect);
            visibleWidth = Math.Clamp(Math.Max(120, visibleWidth * 1.22f), 1, _contentScene.StageWidth);
            _stage.SetVisibleWorldWidth(visibleWidth);
            var center = new PointF(bounds.Left + bounds.Width * 0.5f, bounds.Top + bounds.Height * 0.5f);
            var screenCenter = _stage.WorldToScreen(center.X, center.Y);
            _stage.Pan(_stage.Width * 0.5f - screenCenter.X, _stage.Height * 0.5f - screenCenter.Y);
            _hasFittedContent = true;
        }

        private static void IncludeAllFrameSceneBounds(VectorScene scene, ref bool hasBounds, ref RectangleF bounds)
        {
            for (var i = 0; i < scene.ObjectCount; i++)
            {
                var layer = scene.ObjectLayer[i];
                if (layer >= scene.LayerCount || !scene.IsLayerEffectivelyVisible(layer)) continue;
                var objectBounds = scene.GetObjectWorldBounds(i);
                bounds = hasBounds ? RectangleF.Union(bounds, objectBounds) : objectBounds;
                hasBounds = true;
            }
        }

        private static void IncludeSceneBounds(VectorScene scene, int frame, ref bool hasBounds, ref RectangleF bounds)
        {
            for (var i = 0; i < scene.ObjectCount; i++)
            {
                if (!scene.IsObjectActive(i, frame)) continue;
                var objectBounds = scene.GetObjectWorldBounds(i);
                bounds = hasBounds ? RectangleF.Union(bounds, objectBounds) : objectBounds;
                hasBounds = true;
            }
        }

        private static int CountActiveObjects(VectorScene scene, int frame)
        {
            var count = 0;
            for (var i = 0; i < scene.ObjectCount; i++)
            {
                if (scene.IsObjectActive(i, frame)) count++;
            }

            return count;
        }

        private static void ConfigurePreviewLabel(Label label, Color color, Font font)
        {
            label.Dock = DockStyle.Fill;
            label.ForeColor = color;
            label.BackColor = Theme.PanelStrong;
            label.Font = font;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
            label.Margin = Padding.Empty;
        }

        private static string SingleLine(string value)
        {
            return value.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
        }
    }

    private sealed class PromptDialog : ModernDialogForm
    {
        private readonly TextBox _input = new();
        private string _value = "";

        private PromptDialog(string title, string label, string initialValue)
            : base(title, new Size(440, 224))
        {
            DialogContent.Controls.Add(new Label
            {
                Text = label,
                Dock = DockStyle.Top,
                Height = 28,
                ForeColor = Theme.Text,
                BackColor = Theme.Panel,
                Font = Theme.UiFont(9.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft
            });

            _input.Dock = DockStyle.Top;
            _input.Height = 30;
            Theme.StyleTextBox(_input);
            _input.Text = initialValue;
            DialogContent.Controls.Add(_input);
            _input.BringToFront();

            var ok = AddDialogAction(
                "OK",
                DialogResult.OK,
                DialogActionStyle.Primary,
                () =>
                {
                    _value = _input.Text.Trim();
                    return _value.Length > 0;
                });
            var cancel = AddDialogAction("Cancel", DialogResult.Cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            UiLocalization.Watch(this);
        }

        public static bool TryAsk(IWin32Window owner, string title, string label, out string value)
        {
            return TryAsk(owner, title, label, "", out value);
        }

        public static bool TryAsk(
            IWin32Window owner,
            string title,
            string label,
            string initialValue,
            out string value)
        {
            using var dialog = new PromptDialog(title, label, initialValue);
            var result = dialog.ShowDialog(owner);
            value = dialog._value;
            return result == DialogResult.OK;
        }
    }
}
