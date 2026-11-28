namespace WebClient.Data;

public sealed class TagCatalog(LabelingDatabase database)
{
    public IReadOnlyList<VerseTagRow> Tags { get; private set; } = [];
    public IReadOnlyList<BibleBookRow> Books { get; private set; } = [];
    public IReadOnlyList<VerseTagParentLink> Links { get; private set; } = [];
    public IReadOnlyDictionary<int, VerseTagRow> TagsById { get; private set; } = new Dictionary<int, VerseTagRow>();
    public IReadOnlyDictionary<string, int> LabelCounts { get; private set; } = new Dictionary<string, int>();
    public TagIndex Index { get; private set; } = null!;
    public int MatchedVerseCount { get; private set; }
    public bool Loaded { get; private set; }

    bool tagNamesLoaded;
    bool booksLoaded;

    public async Task LoadAsync()
    {
        if (Loaded)
            return;

        var tags = tagNamesLoaded
            ? Tags
            : await database.GetVerseTagsAsync();
        if (!booksLoaded)
            Books = (await database.GetBooksAsync(LabelingDatabase.DefaultBookOrderCode)).ToList();

        var links = (await database.GetVerseTagParentLinksAsync()).ToList();
        UseTags(tags, links);
        Loaded = true;
        tagNamesLoaded = true;
        booksLoaded = true;
    }

    public async Task LoadTagNamesAsync()
    {
        if (Loaded || tagNamesLoaded)
            return;

        UseTags(await database.GetVerseTagsAsync(), []);
        tagNamesLoaded = true;
    }

    public async Task LoadBookNamesAsync()
    {
        if (Loaded || booksLoaded)
            return;

        Books = (await database.GetBooksAsync(LabelingDatabase.DefaultBookOrderCode)).ToList();
        booksLoaded = true;
    }

    public void Reset()
    {
        Tags = [];
        Links = [];
        Books = [];
        TagsById = new Dictionary<int, VerseTagRow>();
        LabelCounts = new Dictionary<string, int>();
        Index = TagIndex.Create([], []);
        MatchedVerseCount = 0;
        Loaded = false;
        tagNamesLoaded = false;
        booksLoaded = false;
    }

    void UseTags(IReadOnlyList<VerseTagRow> tags, IReadOnlyList<VerseTagParentLink> links)
    {
        Tags = tags;
        Links = links;
        TagsById = tags.ToDictionary(tag => tag.Id);
        LabelCounts = tags
            .GroupBy(tag => tag.Label, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        Index = TagIndex.Create(tags, links);
    }

    public async Task RefreshCountsAsync(
        IReadOnlySet<int> openParentIds,
        TagCountFilter filter,
        bool countMatches)
    {
        ClearCounts();
        MatchedVerseCount = countMatches
            ? await database.CountMatchingVersesAsync(filter)
            : 0;
        await CountExpandedAsync(openParentIds, openParentIds, filter);
    }

    public async Task CountExpandedAsync(
        IReadOnlyCollection<int> parentsToCount,
        IReadOnlySet<int> openParentIds,
        TagCountFilter filter)
    {
        if (parentsToCount.Count == 0)
            return;

        var childIds = new HashSet<int>();
        foreach (var parentId in parentsToCount)
        {
            foreach (var childId in Index.ChildrenOf(parentId))
            {
                if (Index.ChildrenOf(childId).Count > 0 || openParentIds.Contains(childId))
                    continue;

                if (TagsById.TryGetValue(childId, out var child) && child.CountKnown)
                    continue;

                childIds.Add(childId);
            }
        }

        if (childIds.Count == 0)
            return;

        var direct = await database.CountDirectVersesAsync(childIds, filter);
        foreach (var childId in childIds)
        {
            if (!TagsById.TryGetValue(childId, out var child))
                continue;

            child.VerseCount = direct.GetValueOrDefault(childId);
            child.CountKnown = true;
        }
    }

    public void ClearCounts()
    {
        foreach (var tag in Tags)
        {
            tag.VerseCount = 0;
            tag.CountKnown = false;
        }

        MatchedVerseCount = 0;
    }

    public string ChipText(VerseTagRow tag) =>
        LabelCounts[tag.Label] > 1 ? Index.PathOf(tag.Id) : tag.Label;
}
