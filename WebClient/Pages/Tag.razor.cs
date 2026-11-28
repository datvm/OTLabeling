using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Tag
{
    readonly TagFilterSelection selection = new();

    [Parameter]
    public int Id { get; set; }

    [SupplyParameterFromQuery(Name = "q")]
    public string? KeywordQuery { get; set; }

    [SupplyParameterFromQuery(Name = "books")]
    public string[]? BookQuery { get; set; }

    [SupplyParameterFromQuery(Name = "tags")]
    public int[]? TagQueryIds { get; set; }

    [SupplyParameterFromQuery(Name = "op")]
    public string? OperatorQuery { get; set; }

    [SupplyParameterFromQuery(Name = "topics")]
    public string[]? TopicQuery { get; set; }

    VerseTagRow? tag;
    List<VerseTagRef> parents = [];
    List<TaggedVerseRow>? allVerses;
    List<TaggedVerseRow>? verses;
    List<TagListRow> rows = [];
    List<int> bookIds = [];
    List<string> chapterKeys = [];
    HashSet<int> closedBooks = [];
    HashSet<string> openChapters = [];
    int loadedId;
    int loadVersion;
    int topicVersion;
    HashSet<int>? topicVerseIds;
    HashSet<int> chipsLoaded = [];
    string topicKey = "";
    string? writtenHref;
    string? error;
    bool databaseReady;

    protected override async Task OnParametersSetAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        try
        {
            await Catalog.LoadAsync();
            await Topics.LoadTitlesAsync();
            var current = RelativeUri();
            var ownNavigation = writtenHref is not null
                && selection.MatchesLocation(current, PagePath(), Catalog.Books, Topics.Topics)
                && selection.MatchesLocation(writtenHref, PagePath(), Catalog.Books, Topics.Topics);
            if (!ownNavigation)
            {
                selection.ApplyQuery(KeywordQuery, BookQuery, TagQueryIds, OperatorQuery, TopicQuery, Catalog.Books, Catalog.TagsById, Topics.Topics);
                writtenHref = current;
            }

            if (loadedId != Id)
                await LoadTag();
            else if (!ownNavigation)
                await ShowVersesAsync();
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    async Task LoadTag()
    {
        var version = ++loadVersion;
        var requestedId = Id;
        error = null;
        tag = null;
        parents = [];
        allVerses = null;
        verses = null;
        rows = [];
        topicVersion++;
        topicKey = "";
        topicVerseIds = null;
        chipsLoaded = [];
        bookIds = [];
        chapterKeys = [];
        closedBooks = [];
        openChapters = [];

        var row = await Db.GetVerseTagAsync(requestedId);
        if (version != loadVersion)
            return;

        if (row is null)
        {
            error = $"No tag has id {requestedId}.";
            return;
        }

        var parentRows = (await Db.GetVerseTagParentsAsync(requestedId)).ToList();
        if (version != loadVersion)
            return;

        var verseRows = (await Db.GetVersesForTagAsync(requestedId)).ToList();
        if (version != loadVersion)
            return;

        loadedId = requestedId;
        tag = row;
        parents = parentRows;
        allVerses = verseRows;
        await ShowVersesAsync();
    }

    async Task OnFilterChanged()
    {
        try
        {
            await ShowVersesAsync();
            selection.RefreshSuggestions(Catalog);
            SyncUrl();
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    async Task OnCleared()
    {
        selection.Clear(Catalog.TagsById);
        await OnFilterChanged();
    }

    async Task ShowVersesAsync()
    {
        if (allVerses is null || !Catalog.Loaded)
            return;

        var version = ++topicVersion;
        var source = allVerses;
        var key = TopicFilterKey();
        HashSet<int>? matches = null;
        if (key.Length > 0)
        {
            if (key == topicKey && topicVerseIds is not null)
                matches = topicVerseIds;
            else if (!TryTopicConstraints(out var constraints))
                matches = [];
            else
            {
                var ids = new List<int>(source.Count);
                foreach (var verse in source)
                    ids.Add(verse.VerseId);

                matches = await Db.GetVerseIdsMatchingTopicsAsync(ids, constraints);
            }
        }

        if (version != topicVersion || !ReferenceEquals(source, allVerses))
            return;

        topicKey = key;
        topicVerseIds = matches;
        verses = source.Where(MatchesFilter).ToList();
        await EnsureOpenChipsAsync();
        if (version != topicVersion || !ReferenceEquals(source, allVerses))
            return;

        RebuildRows();
    }

    async Task EnsureOpenChipsAsync()
    {
        if (verses is null)
            return;

        var pending = new List<TaggedVerseRow>();
        foreach (var verse in verses)
        {
            if (closedBooks.Contains(verse.BookId))
                continue;

            if (!openChapters.Contains(verse.BookId + ":" + verse.Chapter))
                continue;

            if (chipsLoaded.Contains(verse.VerseId))
                continue;

            pending.Add(verse);
        }

        if (pending.Count == 0)
            return;

        var version = loadVersion;
        var ids = new List<int>(pending.Count);
        foreach (var verse in pending)
            ids.Add(verse.VerseId);

        var chips = await Db.GetTopicChipsByVerseAsync(ids);
        if (version != loadVersion)
            return;

        foreach (var verse in pending)
        {
            chipsLoaded.Add(verse.VerseId);
            if (chips.TryGetValue(verse.VerseId, out var verseChips))
                verse.Topics = verseChips;
        }
    }

    void RebuildRows()
    {
        var next = new List<TagListRow>();
        var nextBookIds = new List<int>();
        var nextChapterKeys = new List<string>();
        if (verses is not null)
        {
            var index = 0;
            while (index < verses.Count)
            {
                var book = verses[index];
                var bookStart = index;
                while (index < verses.Count && verses[index].BookId == book.BookId)
                    index++;

                var bookOpen = !closedBooks.Contains(book.BookId);
                nextBookIds.Add(book.BookId);
                next.Add(new TagListRow
                {
                    Kind = TagListKind.Book,
                    Key = $"b{book.BookId}",
                    BookId = book.BookId,
                    BookCode = book.BookCode,
                    BookName = book.BookName,
                    Count = index - bookStart,
                    Open = bookOpen,
                });

                var chapterIndex = bookStart;
                while (chapterIndex < index)
                {
                    var chapter = verses[chapterIndex];
                    var chapterStart = chapterIndex;
                    while (chapterIndex < index && verses[chapterIndex].Chapter == chapter.Chapter)
                        chapterIndex++;

                    var chapterKey = $"{book.BookId}:{chapter.Chapter}";
                    nextChapterKeys.Add(chapterKey);
                    if (!bookOpen)
                        continue;

                    var chapterOpen = openChapters.Contains(chapterKey);
                    next.Add(new TagListRow
                    {
                        Kind = TagListKind.Chapter,
                        Key = "c" + chapterKey,
                        BookId = book.BookId,
                        BookCode = book.BookCode,
                        Chapter = chapter.Chapter,
                        ChapterKey = chapterKey,
                        Count = chapterIndex - chapterStart,
                        Open = chapterOpen,
                    });
                    if (!chapterOpen)
                        continue;

                    for (var verseIndex = chapterStart; verseIndex < chapterIndex; verseIndex++)
                    {
                        var verse = verses[verseIndex];
                        next.Add(new TagListRow
                        {
                            Kind = TagListKind.Verse,
                            Key = $"v{book.BookId}:{chapter.Chapter}:{verse.VerseNumber}",
                            Verse = verse,
                        });
                    }
                }
            }
        }

        bookIds = nextBookIds;
        chapterKeys = nextChapterKeys;
        rows = next;
    }

    bool MatchesFilter(TaggedVerseRow verse)
    {
        if (selection.BookIds.Count > 0 && !selection.BookIds.Contains(verse.BookId))
            return false;

        if (selection.TopicAnswers.Count > 0 && (topicVerseIds is null || !topicVerseIds.Contains(verse.VerseId)))
            return false;

        if (selection.TagIds.Count == 0)
            return true;

        if (selection.MatchAnyTag)
        {
            foreach (var tagId in selection.TagIds)
            {
                if (VerseHas(verse, tagId))
                    return true;
            }

            return false;
        }

        foreach (var tagId in selection.TagIds)
        {
            if (!VerseHas(verse, tagId))
                return false;
        }

        return true;
    }

    string TopicFilterKey()
    {
        if (selection.TopicAnswers.Count == 0)
            return "";

        var parts = new List<string>();
        foreach (var topic in Topics.Topics)
        {
            if (selection.TopicAnswers.TryGetValue(topic.Code, out var answer))
                parts.Add(topic.Code + "=" + answer);
        }

        return string.Join('\n', parts);
    }

    bool TryTopicConstraints(out List<TopicCountConstraint> constraints)
    {
        constraints = [];
        foreach (var topic in Topics.Topics)
        {
            if (!selection.TopicAnswers.TryGetValue(topic.Code, out var answer))
                continue;

            if (topic.Kind is TopicKinds.Score or TopicKinds.Choice)
            {
                if (!TopicOptionFilter.TryParse(answer, topic, out var option, out var min, out var max) || option is null)
                    return false;

                constraints.Add(new TopicCountConstraint
                {
                    Code = topic.Code,
                    Kind = topic.Kind,
                    Answer = answer,
                    OptionId = option.Id,
                    MinProbability = min,
                    MaxProbability = max,
                });
                continue;
            }

            if (answer is not ("Yes" or "No" or "Ambiguous"))
                return false;

            constraints.Add(new TopicCountConstraint
            {
                Code = topic.Code,
                Kind = topic.Kind,
                Answer = answer,
            });
        }

        return constraints.Count == selection.TopicAnswers.Count;
    }

    bool VerseHas(TaggedVerseRow verse, int tagId)
    {
        foreach (var chain in verse.Tags)
        {
            foreach (var item in chain)
            {
                if (Catalog.Index.Covers(tagId, item.Id))
                    return true;
            }
        }

        return false;
    }

    void SyncUrl()
    {
        var path = PagePath();
        var href = selection.Href(path, Catalog.Books, Topics.Topics);
        if (selection.MatchesLocation(RelativeUri(), path, Catalog.Books, Topics.Topics))
        {
            writtenHref = href;
            return;
        }

        writtenHref = href;
        Navigation.NavigateTo(href, replace: true);
    }

    string PagePath() => $"tags/{Id}";

    string TagHref(int id) => selection.Href($"tags/{id}", Catalog.Books, Topics.Topics);

    string RelativeUri() => Navigation.ToBaseRelativePath(Navigation.Uri);

    EventCallback BookToggle(int bookId) =>
        EventCallback.Factory.Create(this, () => ToggleBook(bookId));

    void ToggleBook(int bookId)
    {
        if (!closedBooks.Add(bookId))
            closedBooks.Remove(bookId);

        RebuildRows();
    }

    EventCallback ChapterToggle(string key) =>
        EventCallback.Factory.Create(this, () => ToggleChapter(key));

    async Task ToggleChapter(string key)
    {
        if (!openChapters.Add(key))
        {
            openChapters.Remove(key);
            RebuildRows();
            return;
        }

        try
        {
            await EnsureOpenChipsAsync();
            RebuildRows();
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    async Task ExpandAll()
    {
        foreach (var bookId in bookIds)
            closedBooks.Remove(bookId);

        openChapters.Clear();
        foreach (var key in chapterKeys)
            openChapters.Add(key);

        try
        {
            await EnsureOpenChipsAsync();
            RebuildRows();
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    void CollapseAll()
    {
        foreach (var bookId in bookIds)
            closedBooks.Add(bookId);

        openChapters.Clear();
        RebuildRows();
    }

    enum TagListKind
    {
        Book,
        Chapter,
        Verse,
    }

    sealed class TagListRow
    {
        public TagListKind Kind { get; init; }
        public string Key { get; init; } = "";
        public int BookId { get; init; }
        public string BookCode { get; init; } = "";
        public string BookName { get; init; } = "";
        public int Chapter { get; init; }
        public string ChapterKey { get; init; } = "";
        public int Count { get; init; }
        public bool Open { get; init; }
        public TaggedVerseRow? Verse { get; init; }
    }

}
