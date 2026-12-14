﻿﻿﻿namespace VectorAnimationEngine;

internal enum HierarchyNodeKind
{
    Scene,
    LayersRoot,
    Layer,
    ObjectsRoot,
    Object
}

internal sealed class HierarchySelectionChangedEventArgs : EventArgs
{
    public HierarchySelectionChangedEventArgs(HierarchyNodeKind kind, int index, string text)
    {
        Kind = kind;
        Index = index;
        Text = text;
    }

    public HierarchyNodeKind Kind { get; }
    public int Index { get; }
    public string Text { get; }
}

internal sealed class HierarchyPanel : UserControl
{
    private const int MaxLayerNodes = 256;
    private const int MaxObjectNodes = 512;

    private readonly Label _title = new();
    private readonly Label _summary = new();
    private readonly TreeView _tree = new();
    private readonly ModernTextInput _search = new() { SearchAppearance = true, PlaceholderText = UiLocalization.T("Search layers or object types..."), Dock = DockStyle.Top };
    private readonly Button _loadMore = new() { Text = UiLocalization.T("Load more layers and objects"), Dock = DockStyle.Bottom };
    private readonly System.Windows.Forms.Timer _searchTimer = new() { Interval = 140 };
    private int _layerNodeLimit = MaxLayerNodes;
    private int _objectNodeLimit = MaxObjectNodes;
    public Func<int, string>? ObjectNameResolver { get; set; }
    private VectorScene? _scene;
    private TreeNode? _sceneNode;
    private TreeNode? _layersRoot;
    private TreeNode? _objectsRoot;
    private bool _refreshPending;
    private bool _forceRefreshPending;
    private bool _updating;
    private string _presentedQuery = "";

    public HierarchyPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        MinimumSize = new Size(220, 220);
        Padding = new Padding(10);

        _title.Text = UiLocalization.T("Hierarchy");
        _title.Dock = DockStyle.Top;
        _title.Height = 28;
        InspectorModuleStyle.StylePageTitle(_title);
        _title.BackColor = Theme.Panel;
        _title.TextAlign = ContentAlignment.MiddleLeft;
        Controls.Add(_title);

        _summary.Dock = DockStyle.Top;
        _summary.Height = 24;
        _summary.ForeColor = Theme.Muted;
        _summary.BackColor = Theme.Panel;
        _summary.Font = Theme.UiFont();
        _summary.TextAlign = ContentAlignment.MiddleLeft;
        _summary.AutoEllipsis = true;
        Controls.Add(_summary);

        _tree.Dock = DockStyle.Fill;
        Theme.StyleTreeView(_tree);
        _tree.AfterSelect += (_, e) => RaiseSelection(e.Node);
        _tree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RaiseFocusRequest(e.Node);
        };
        _tree.PreviewKeyDown += (_, e) =>
        {
            if (e.KeyData == Keys.Enter) e.IsInputKey = true;
        };
        _tree.KeyDown += (_, e) =>
        {
            if (e.KeyData != Keys.Enter) return;
            e.SuppressKeyPress = true;
            RaiseFocusRequest(_tree.SelectedNode);
        };
        Controls.Add(_tree);

        Theme.StyleTextBox(_search);
        Theme.StyleStandardButton(_loadMore);
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); RefreshScene(); };
        _loadMore.Click += (_, _) =>
        {
            var top = _tree.IsHandleCreated ? _tree.TopNode : null;
            _layerNodeLimit = (int)Math.Min(int.MaxValue, (long)_layerNodeLimit + MaxLayerNodes);
            _objectNodeLimit = (int)Math.Min(int.MaxValue, (long)_objectNodeLimit + MaxObjectNodes);
            RefreshScene();
            if (top?.TreeView == _tree && _tree.TopNode != top) _tree.TopNode = top;
        };
        Controls.Add(_search);
        Controls.Add(_loadMore);

        UiLocalization.LanguageChanged += OnLanguageChanged;
        // Top docking follows reverse z-order. Keep the heading and counts above the filter.
        _summary.SendToBack();
        _title.SendToBack();
        _tree.BringToFront();
        RebuildPlaceholder();
    }

    public event EventHandler<HierarchySelectionChangedEventArgs>? HierarchySelectionChanged;
    public event EventHandler<HierarchySelectionChangedEventArgs>? HierarchyFocusRequested;

    public TreeNode? SelectedNode
    {
        get
        {
            ApplyPendingRefresh();
            return _tree.SelectedNode;
        }
    }

    public void BindScene(VectorScene scene)
    {
        if (!ReferenceEquals(_scene, scene))
        {
            _scene = scene;
            _layerNodeLimit = MaxLayerNodes;
            _objectNodeLimit = MaxObjectNodes;
            _sceneNode = null;
        }
        RefreshScene();
    }

    public void ClearScene()
    {
        _scene = null;
        _searchTimer.Stop();
        _refreshPending = _forceRefreshPending = false;
        RebuildPlaceholder();
    }

    public void RefreshScene(bool force = false)
    {
        // The floating hierarchy is normally closed. Keep only the latest binding
        // until the tree is shown or an explicit selection needs its nodes.
        _refreshPending = true;
        _forceRefreshPending |= force;
        if (Visible) ApplyPendingRefresh();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) ApplyPendingRefresh();
    }

    public void SelectLayer(int layerIndex)
    {
        if (_scene is not null && layerIndex >= _layerNodeLimit && layerIndex < _scene.LayerCount)
        {
            _layerNodeLimit = layerIndex + 1;
            _refreshPending = true;
        }
        ApplyPendingRefresh();
        SelectNode(_layersRoot, layerIndex);
    }

    public void SelectObject(int objectIndex)
    {
        if (_scene is not null && objectIndex >= _objectNodeLimit && objectIndex < _scene.ObjectCount)
        {
            _objectNodeLimit = objectIndex + 1;
            _refreshPending = true;
        }
        ApplyPendingRefresh();
        SelectNode(_objectsRoot, objectIndex);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    private void ApplyPendingRefresh()
    {
        if (!_refreshPending || _updating) return;
        _searchTimer.Stop();
        var force = _forceRefreshPending;
        _refreshPending = _forceRefreshPending = false;
        if (_scene is not { } scene)
        {
            RebuildPlaceholder();
            return;
        }

        var query = _search.Text.Trim();
        var revealResults = query.Length > 0 && query != _presentedQuery;
        HierarchyNodeTag? selection = null;
        try
        {
            if (_sceneNode is null || _layersRoot is null || _objectsRoot is null)
            {
                BeginTreeUpdate();
                _tree.Nodes.Clear();
                _sceneNode = TaggedNode(UiLocalization.T("Scene"), HierarchyNodeKind.Scene);
                _layersRoot = TaggedNode(UiLocalization.T("Layers"), HierarchyNodeKind.LayersRoot);
                _objectsRoot = TaggedNode(UiLocalization.T("Objects"), HierarchyNodeKind.ObjectsRoot);
                _sceneNode.Nodes.AddRange([_layersRoot, _objectsRoot]);
                _tree.Nodes.Add(_sceneNode);
                revealResults = true;
            }
            else
            {
                selection = _tree.SelectedNode?.Tag as HierarchyNodeTag?;
            }

            SetTextIfChanged(_sceneNode, UiLocalization.T("Scene"));
            SetTextIfChanged(_layersRoot, $"{UiLocalization.T("Layers")} ({scene.LayerCount})");
            SetTextIfChanged(_objectsRoot, $"{UiLocalization.T("Objects")} ({scene.ObjectCount})");
            var moreLayers = RefreshBranch(scene, _layersRoot, true, _layerNodeLimit, query, force, revealResults);
            var moreObjects = RefreshBranch(scene, _objectsRoot, false, _objectNodeLimit, query, force, revealResults);
            if (revealResults) _sceneNode.Expand();
            if (_updating && selection is { } selected)
            {
                RestoreSelection(scene, selected);
            }
            _presentedQuery = query;
            SetTextIfChanged(_summary, $"{scene.LayerCount} {UiLocalization.T("layers")}, {scene.ObjectCount} {UiLocalization.T("objects")}");
            _loadMore.Visible = moreLayers || moreObjects;
        }
        finally
        {
            EndTreeUpdate();
        }
    }

    private void RebuildPlaceholder()
    {
        _sceneNode = null;
        _layersRoot = null;
        _objectsRoot = null;
        BeginTreeUpdate();
        try
        {
            _tree.Nodes.Clear();
            _tree.Nodes.Add(PlainNode(UiLocalization.T("No scene selected")));
            _summary.Text = UiLocalization.T("Select a scene to inspect its layers and objects.");
            _loadMore.Visible = false;
        }
        finally
        {
            EndTreeUpdate();
        }
    }

    // BeginUpdate/EndUpdate itself repaints the TreeView. Only enter a batch
    // on the first actual row change, never just to compare a presentation.
    private void BeginTreeUpdate()
    {
        if (_updating) return;
        _updating = true;
        _tree.BeginUpdate();
    }

    private void EndTreeUpdate()
    {
        if (!_updating) return;
        _updating = false;
        _tree.EndUpdate();
        Theme.RefreshTreeViewRowInteraction(_tree);
    }

    private string LayerNodeText(int index)
    {
        if (_scene is null) return string.Empty;
        var name = _scene.LayerNames[index];
        var hidden = !_scene.LayerVisible[index];
        var opacity = _scene.LayerOpacity[index];
        var showOpacity = opacity < 0.999f;
        if (!hidden && !showOpacity) return name;
        var status = hidden && showOpacity
            ? $"{UiLocalization.T("Hidden")}, {opacity:P0}"
            : hidden
                ? UiLocalization.T("Hidden")
                : opacity.ToString("P0");
        return $"{name} — {status}";
    }

    private bool RefreshBranch(
        VectorScene scene,
        TreeNode root,
        bool layers,
        int limit,
        string query,
        bool force,
        bool revealResults)
    {
        var count = layers ? scene.LayerCount : scene.ObjectCount;
        var wasEmpty = root.Nodes.Count == 0;
        var row = 0;
        var more = false;
        for (var index = 0; index < count; index++)
        {
            if (row == limit && query.Length == 0)
            {
                more = true;
                break;
            }
            var existing = row < root.Nodes.Count ? root.Nodes[row] : null;
            HierarchyNodeTag tag;
            string text;
            if (layers)
            {
                if (query.Length > 0 && !scene.LayerNames[index].Contains(query, StringComparison.CurrentCultureIgnoreCase)) continue;
                tag = new HierarchyNodeTag(HierarchyNodeKind.Layer, index, scene.LayerIds[index]);
                text = LayerNodeText(index);
            }
            else
            {
                text = ObjectLabel(scene, index, force ? null : existing, out tag);
                if (query.Length > 0 && !text.Contains(query, StringComparison.CurrentCultureIgnoreCase)) continue;
            }
            if (row == limit)
            {
                more = true;
                break;
            }

            if (existing?.Tag is not HierarchyNodeTag previous)
            {
                BeginTreeUpdate();
                existing?.Remove(); // Previous overflow hint.
                existing = new TreeNode(text) { Tag = tag };
                root.Nodes.Add(existing);
            }
            else
            {
                if (previous != tag)
                {
                    BeginTreeUpdate();
                    existing.Tag = tag;
                }
                SetTextIfChanged(existing, text);
            }

            if (layers)
            {
                var background = LayerNodeBackground(index);
                if (existing.BackColor != background)
                {
                    BeginTreeUpdate();
                    existing.BackColor = background;
                }
            }
            row++;
        }

        var keepHint = more && root.Nodes.Count > row && root.Nodes[row].Tag is null;
        var retained = keepHint ? row + 1 : row;
        while (root.Nodes.Count > retained)
        {
            BeginTreeUpdate();
            root.Nodes.RemoveAt(root.Nodes.Count - 1);
        }
        if (more)
        {
            var hint = query.Length == 0
                ? string.Format(UiLocalization.T("{0} more results — use Load more"), count - row)
                : UiLocalization.T("More results are available. Use Load more.");
            if (!keepHint)
            {
                BeginTreeUpdate();
                root.Nodes.Add(PlainNode(hint));
            }
            else SetTextIfChanged(root.Nodes[row], hint);
        }
        if (row > 0 && (wasEmpty || revealResults) && !root.IsExpanded) root.Expand();
        return more;
    }

    private string ObjectLabel(VectorScene scene, int index, TreeNode? existing, out HierarchyNodeTag tag)
    {
        // Asset names can change independently of the scene. Only reuse generated
        // labels after checking all their inputs, including the source index.
        if (ObjectNameResolver?.Invoke(index) is { Length: > 0 } name)
        {
            tag = new HierarchyNodeTag(HierarchyNodeKind.Object, index);
            return name;
        }

        var layer = index < scene.ObjectLayer.Length ? scene.ObjectLayer[index] : 0;
        var layerName = layer < scene.LayerNames.Length ? scene.LayerNames[layer] : layer.ToString();
        ShapeKind? shape = index < scene.ShapeKind.Length ? scene.ShapeKind[index] : null;
        tag = new HierarchyNodeTag(HierarchyNodeKind.Object, index, LayerName: layerName, Shape: shape);
        if (existing?.Tag is HierarchyNodeTag previous && previous == tag) return existing.Text;
        var kind = UiLocalization.T(shape?.ToString() ?? "Object");
        return $"{kind} {index:000000} · {layerName}";
    }

    private void SetTextIfChanged(TreeNode node, string text)
    {
        if (node.Text == text) return;
        BeginTreeUpdate();
        node.Text = text;
    }

    private void OnLanguageChanged() => RefreshScene(force: true);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiLocalization.LanguageChanged -= OnLanguageChanged;
            _searchTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private Color LayerNodeBackground(int layerIndex)
    {
        if (_scene is null || layerIndex < 0 || layerIndex >= _scene.LayerCount) return Theme.Panel;
        return Theme.Mix(Theme.Panel, _scene.GetLayerColor(layerIndex), Theme.IsLight ? 0.18f : 0.26f);
    }

    private static void SetTextIfChanged(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal)) label.Text = text;
    }

    private void RaiseSelection(TreeNode? node)
    {
        if (_updating || node?.Tag is not HierarchyNodeTag tag) return;
        HierarchySelectionChanged?.Invoke(this, new HierarchySelectionChangedEventArgs(tag.Kind, tag.Index, node.Text));
    }

    private void RaiseFocusRequest(TreeNode? node)
    {
        if (_scene is null
            || node?.Tag is not HierarchyNodeTag tag
            || tag.Index < 0
            || tag.Kind is not (HierarchyNodeKind.Layer or HierarchyNodeKind.Object)
            || tag.Kind == HierarchyNodeKind.Layer && tag.Index >= _scene.LayerCount
            || tag.Kind == HierarchyNodeKind.Object && tag.Index >= _scene.ObjectCount)
        {
            return;
        }

        HierarchyFocusRequested?.Invoke(
            this,
            new HierarchySelectionChangedEventArgs(tag.Kind, tag.Index, node.Text));
    }

    private void RestoreSelection(VectorScene scene, HierarchyNodeTag selected)
    {
        if (selected.Kind is not (HierarchyNodeKind.Layer or HierarchyNodeKind.Object)) return;
        var layer = selected.Kind == HierarchyNodeKind.Layer;
        var index = selected.Index;
        if (layer && (index >= scene.LayerCount || scene.LayerIds[index] != selected.LayerId))
        {
            index = Array.IndexOf(scene.LayerIds, selected.LayerId);
        }
        var match = FindNode(layer ? _layersRoot : _objectsRoot, index);
        if (!ReferenceEquals(_tree.SelectedNode, match)) _tree.SelectedNode = match;
    }

    private void SelectNode(TreeNode? root, int index)
    {
        if (FindNode(root, index) is not { } match) return;
        _tree.SelectedNode = match;
        match.EnsureVisible();
    }

    private static TreeNode? FindNode(TreeNode? root, int index)
    {
        if (root is null || index < 0) return null;
        // Both filtered and unfiltered branches follow scene order. The only
        // untagged node, if present, is the trailing "Load more" hint.
        var low = 0;
        var high = Math.Min(index, root.Nodes.Count - 1);
        while (low <= high)
        {
            var mid = low + (high - low) / 2;
            var node = root.Nodes[mid];
            if (node.Tag is not HierarchyNodeTag tag || tag.Index > index) high = mid - 1;
            else if (tag.Index < index) low = mid + 1;
            else return node;
        }
        return null;
    }

    private static TreeNode TaggedNode(string text, HierarchyNodeKind kind) =>
        new(text) { Tag = new HierarchyNodeTag(kind, -1) };

    private static TreeNode PlainNode(string text) => new(text) { ForeColor = Theme.Muted };

    private readonly record struct HierarchyNodeTag(
        HierarchyNodeKind Kind,
        int Index,
        string? LayerId = null,
        string? LayerName = null,
        ShapeKind? Shape = null);
}
