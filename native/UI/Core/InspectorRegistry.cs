namespace VectorAnimationEngine;

// Stable identifiers. Neither shortcut assignment nor visual order depends on enum order.
internal enum InspectorCategory
{
    None, Color, Physics, Camera, Scene, Tools, Document, Extension, Environment, FlaDiagnostics, Characters, Particles
}

/// <summary>One workbench's page definitions, in navigation order. The WinForms parent owns the views.</summary>
internal sealed class InspectorRegistry
{
    internal sealed record Page(InspectorCategory Id, string Title, SvgIconKind Icon, Control View,
        Keys Shortcut = Keys.None, Func<bool>? CanOpen = null, Func<WorkspaceView?>? RequiredWorkspace = null);

    internal sealed class Group
    {
        public Group(Page page) : this(page.Id, page.Title, page.Icon, null, page) { }

        public Group(InspectorCategory id, string title, SvgIconKind icon, Panel? navigation, params Page[] pages)
        {
            if (!pages.Any(page => page.Id == id) || (pages.Length > 1 && navigation is null))
                throw new ArgumentException("A group needs a default page and navigation for multiple pages.");
            Id = id;
            Title = title;
            Icon = icon;
            Navigation = navigation;
            Pages = Array.AsReadOnly(pages.ToArray());
        }

        public string Title { get; }
        public SvgIconKind Icon { get; }
        public Panel? Navigation { get; }
        public IReadOnlyList<Page> Pages { get; }
        public InspectorCategory Id { get; }
    }

    private readonly Dictionary<InspectorCategory, Page> _pages = [];
    private readonly Dictionary<InspectorCategory, Group> _owners = [];
    // Ctrl+Alt+3 is consumed for compatibility, but Physics has no page yet.
    private readonly Dictionary<Keys, InspectorCategory> _shortcuts = new() { [Keys.D3] = InspectorCategory.Physics };
    private readonly Control _unavailable;

    public InspectorRegistry(Control unavailable, params Group[] groups)
    {
        _unavailable = unavailable;
        Groups = Array.AsReadOnly(groups.ToArray());
        var controls = new HashSet<Control> { unavailable };
        foreach (var group in Groups)
        {
            if (group.Navigation is { } navigation)
            {
                if (!controls.Add(navigation)) throw new ArgumentException("Duplicate inspector navigation.");
                NavigationCount++;
                SubpageCount += group.Pages.Count;
            }
            foreach (var page in group.Pages)
            {
                if (!_pages.TryAdd(page.Id, page) || !controls.Add(page.View))
                    throw new ArgumentException($"Duplicate inspector page or view: {page.Id}.");
                if (page.Shortcut != Keys.None && !_shortcuts.TryAdd(page.Shortcut, page.Id))
                    throw new ArgumentException($"Duplicate inspector shortcut: {page.Shortcut}.");
                _owners.Add(page.Id, group);
            }
        }
    }

    public IReadOnlyList<Group> Groups { get; }
    public int NavigationCount { get; }
    public int SubpageCount { get; }
    public bool TryGetShortcut(Keys key, out InspectorCategory id) => _shortcuts.TryGetValue(key, out id);
    public InspectorCategory? GroupOf(InspectorCategory id) =>
        _owners.TryGetValue(id, out var group) ? group.Id : null;
    public bool CanOpen(InspectorCategory id) =>
        _pages.TryGetValue(id, out var page) && (page.CanOpen?.Invoke() ?? true);
    public WorkspaceView? RequiredWorkspace(InspectorCategory id) =>
        _pages.TryGetValue(id, out var page) ? page.RequiredWorkspace?.Invoke() : null;

    public void Mount(Control host)
    {
        void Attach(Control view)
        {
            if (ReferenceEquals(view.Parent, host)) return;
            view.Visible = false;
            view.Dock = DockStyle.Fill;
            host.Controls.Add(view);
        }
        foreach (var page in _pages.Values) Attach(page.View);
        Attach(_unavailable);
    }

    // Eligibility gates navigation. A missing workspace instead shows an explicit switch action.
    public Control Present(InspectorCategory id, out WorkspaceView? required)
    {
        required = RequiredWorkspace(id);
        var active = required.HasValue ? _unavailable : _pages[id].View;
        foreach (var page in _pages.Values)
            if (!ReferenceEquals(page.View, active)) page.View.Visible = false;
        if (!required.HasValue) _unavailable.Visible = false;
        active.Visible = true;
        return active;
    }
}
