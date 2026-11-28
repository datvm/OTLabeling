namespace WebClient.Data;

public sealed class TagIndex
{
    static readonly int[] NoIds = [];

    readonly Dictionary<int, VerseTagRow> byId = [];
    readonly Dictionary<int, List<int>> parentsByChild = [];
    readonly Dictionary<int, List<int>> childrenByParent = [];
    readonly Dictionary<int, string> paths = [];

    TagIndex(IReadOnlyList<VerseTagRow> tags, IReadOnlyList<VerseTagParentLink> links)
    {
        foreach (var tag in tags)
            byId[tag.Id] = tag;

        foreach (var link in links)
        {
            if (!byId.ContainsKey(link.TagId) || !byId.ContainsKey(link.ParentTagId))
                continue;

            Add(parentsByChild, link.TagId, link.ParentTagId);
            Add(childrenByParent, link.ParentTagId, link.TagId);
        }

        var trail = new HashSet<int>();
        foreach (var tag in tags)
            PathFor(tag.Id, trail);
    }

    public static TagIndex Create(IReadOnlyList<VerseTagRow> tags, IReadOnlyList<VerseTagParentLink> links)
        => new(tags, links);

    public string PathOf(int id) => paths[id];

    public IReadOnlyList<int> ChildrenOf(int id) =>
        childrenByParent.TryGetValue(id, out var children) ? children : NoIds;

    public IReadOnlyList<int> ParentsOf(int id) =>
        parentsByChild.TryGetValue(id, out var parents) ? parents : NoIds;

    public bool Covers(int ancestorId, int tagId)
    {
        var stack = new Stack<int>();
        var seen = new HashSet<int>();
        stack.Push(tagId);
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!seen.Add(id))
                continue;
            if (id == ancestorId)
                return true;

            foreach (var parent in ParentsOf(id))
                stack.Push(parent);
        }

        return false;
    }

    string PathFor(int id, HashSet<int> trail)
    {
        if (paths.TryGetValue(id, out var ready))
            return ready;

        var label = byId[id].Label;
        if (!trail.Add(id))
            return label;

        try
        {
            if (!parentsByChild.TryGetValue(id, out var parents) || parents.Count == 0)
            {
                paths[id] = label;
                return label;
            }

            var prefix = new List<string>();
            foreach (var parentId in parents)
                prefix.Add(PathFor(parentId, trail));

            var text = string.Join(" / ", prefix.Distinct(StringComparer.Ordinal)) + " › " + label;
            paths[id] = text;
            return text;
        }
        finally
        {
            trail.Remove(id);
        }
    }

    static void Add(Dictionary<int, List<int>> map, int key, int value)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map.Add(key, list);
        }

        list.Add(value);
    }
}
