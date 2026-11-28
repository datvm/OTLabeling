using WebClient.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Tags
{
    List<VerseTagRow> roots = [];
    Dictionary<int, List<VerseTagRow>> childrenByParent = [];
    List<string> panelPaths = [];
    HashSet<string> openPaths = [];
    bool ready;
    string? error;
    bool databaseReady;
    static readonly TagCountFilter Unfiltered = new();

    protected override async Task OnInitializedAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        try
        {
            await Catalog.LoadAsync();
            RebuildTree();
            ready = true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    void RebuildTree()
    {
        childrenByParent = [];
        var childIds = new HashSet<int>();
        foreach (var link in Catalog.Links)
        {
            if (!Catalog.TagsById.ContainsKey(link.TagId) || !Catalog.TagsById.ContainsKey(link.ParentTagId))
                continue;

            childIds.Add(link.TagId);
            if (!childrenByParent.TryGetValue(link.ParentTagId, out var children))
            {
                children = [];
                childrenByParent.Add(link.ParentTagId, children);
            }

            children.Add(Catalog.TagsById[link.TagId]);
        }

        foreach (var children in childrenByParent.Values)
            children.Sort((left, right) => string.Compare(left.Label, right.Label, StringComparison.Ordinal));

        roots = Catalog.Tags
            .Where(tag => !childIds.Contains(tag.Id))
            .OrderBy(tag => tag.Label, StringComparer.Ordinal)
            .ToList();
        panelPaths = [];
        CollectPaths(roots, "");
    }

    void CollectPaths(IReadOnlyList<VerseTagRow> nodes, string prefix)
    {
        foreach (var tag in nodes)
        {
            if (PanelPath.Contains(prefix, tag.Id))
                continue;

            if (!childrenByParent.TryGetValue(tag.Id, out var children) || children.Count == 0)
                continue;

            var path = PanelPath.Combine(prefix, tag.Id);
            panelPaths.Add(path);
            CollectPaths(children, path);
        }
    }

    static string TagHref(int id) => $"tags/{id}";

    bool IsPanelOpen(string path) => openPaths.Contains(path);

    async Task Toggle(string path)
    {
        if (!openPaths.Add(path))
        {
            openPaths.Remove(path);
            return;
        }

        await CountParentAsync(path);
    }

    async Task ExpandAll()
    {
        openPaths.Clear();
        foreach (var path in panelPaths)
            openPaths.Add(path);

        var openParentIds = OpenParentIds();
        await Catalog.CountExpandedAsync(openParentIds, openParentIds, Unfiltered);
    }

    void CollapseAll() => openPaths.Clear();

    async Task CountParentAsync(string path)
    {
        await Catalog.CountExpandedAsync([ParentId(path)], OpenParentIds(), Unfiltered);
    }

    HashSet<int> OpenParentIds()
    {
        var ids = new HashSet<int>();
        foreach (var path in openPaths)
            ids.Add(ParentId(path));

        return ids;
    }

    static int ParentId(string path) => int.Parse(path[(path.LastIndexOf('/') + 1)..]);
}
