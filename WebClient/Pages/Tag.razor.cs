using Microsoft.AspNetCore.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Tag
{
    [Parameter]
    public int Id { get; set; }

    const int ChapterVerseBudget = 200;

    VerseTagRow? tag;
    List<VerseTagRef> parents = [];
    List<TopicChapterCountRow> chapterCounts = [];
    Dictionary<string, List<TaggedVerseRow>> chapterVerses = [];
    HashSet<string> loadingChapters = [];
    List<TagListRow> rows = [];
    List<int> bookIds = [];
    List<string> chapterKeys = [];
    HashSet<int> closedBooks = [];
    HashSet<string> openChapters = [];
    int loadedId;
    int loadVersion;
    int matchCount;
    string? error;
    bool databaseReady;
    bool versesReady;

    protected override async Task OnParametersSetAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        try
        {
            await Catalog.LoadAsync();
            if (loadedId != Id)
                await LoadTag();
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
        ResetVerses();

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

        loadedId = requestedId;
        tag = row;
        parents = parentRows;
        StateHasChanged();

        var counts = await Db.GetTagChapterCountsAsync(requestedId);
        if (version != loadVersion)
            return;

        chapterCounts = counts.ToList();
        matchCount = 0;
        foreach (var count in chapterCounts)
            matchCount += count.VerseCount;

        RebuildRows();
        versesReady = true;
    }

    void ResetVerses()
    {
        versesReady = false;
        matchCount = 0;
        chapterCounts = [];
        chapterVerses.Clear();
        loadingChapters.Clear();
        rows = [];
        bookIds = [];
        chapterKeys = [];
        closedBooks = [];
        openChapters = [];
    }

    void RebuildRows()
    {
        var next = new List<TagListRow>();
        var nextBookIds = new List<int>();
        var nextChapterKeys = new List<string>();
        var index = 0;
        while (index < chapterCounts.Count)
        {
            var book = chapterCounts[index];
            var bookStart = index;
            var bookCount = 0;
            while (index < chapterCounts.Count && chapterCounts[index].BookId == book.BookId)
            {
                bookCount += chapterCounts[index].VerseCount;
                index++;
            }

            var bookOpen = !closedBooks.Contains(book.BookId);
            nextBookIds.Add(book.BookId);
            next.Add(new TagListRow
            {
                Kind = TagListKind.Book,
                Key = $"b{book.BookId}",
                BookId = book.BookId,
                BookCode = book.BookCode,
                BookName = book.BookName,
                Count = bookCount,
                Open = bookOpen,
            });

            for (var chapterIndex = bookStart; chapterIndex < index; chapterIndex++)
            {
                var chapter = chapterCounts[chapterIndex];
                var chapterKey = ChapterKey(chapter.BookId, chapter.Chapter);
                nextChapterKeys.Add(chapterKey);
                if (!bookOpen)
                    continue;

                var chapterOpen = openChapters.Contains(chapterKey);
                next.Add(new TagListRow
                {
                    Kind = TagListKind.Chapter,
                    Key = "c" + chapterKey,
                    BookId = chapter.BookId,
                    BookCode = chapter.BookCode,
                    Chapter = chapter.Chapter,
                    ChapterKey = chapterKey,
                    Count = chapter.VerseCount,
                    Open = chapterOpen,
                });
                if (!chapterOpen || !chapterVerses.TryGetValue(chapterKey, out var verses))
                    continue;

                foreach (var verse in verses)
                {
                    next.Add(new TagListRow
                    {
                        Kind = TagListKind.Verse,
                        Key = $"v{chapter.BookId}:{chapter.Chapter}:{verse.VerseNumber}",
                        Verse = verse,
                    });
                }
            }
        }

        bookIds = nextBookIds;
        chapterKeys = nextChapterKeys;
        rows = next;
    }

    string TagHref(int id) => $"tags/{id}";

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

        RebuildRows();
        if (chapterVerses.ContainsKey(key))
            return;

        TopicChapterCountRow? chapter = null;
        foreach (var row in chapterCounts)
        {
            if (ChapterKey(row.BookId, row.Chapter) == key)
            {
                chapter = row;
                break;
            }
        }

        if (chapter is null)
            return;

        var version = loadVersion;
        try
        {
            await LoadChapterGroupsAsync([chapter], version);
        }
        catch (Exception ex)
        {
            if (version == loadVersion)
                error = ex.Message;
        }
    }

    async Task ExpandAll()
    {
        var version = loadVersion;
        foreach (var bookId in bookIds)
            closedBooks.Remove(bookId);

        openChapters.Clear();
        foreach (var key in chapterKeys)
            openChapters.Add(key);

        RebuildRows();
        StateHasChanged();
        try
        {
            await LoadChapterGroupsAsync(chapterCounts, version);
        }
        catch (Exception ex)
        {
            if (version == loadVersion)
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

    async Task LoadChapterGroupsAsync(IReadOnlyList<TopicChapterCountRow> requested, int version)
    {
        if (version != loadVersion || tag is null)
            return;

        var pending = new List<TopicChapterCountRow>();
        foreach (var group in requested)
        {
            var key = ChapterKey(group.BookId, group.Chapter);
            if (!openChapters.Contains(key) || chapterVerses.ContainsKey(key) || !loadingChapters.Add(key))
                continue;

            pending.Add(group);
        }

        if (pending.Count == 0)
            return;

        try
        {
            var batch = new List<TopicChapterCountRow>();
            var batchCount = 0;
            foreach (var group in pending)
            {
                if (batch.Count > 0 && batchCount + group.VerseCount > ChapterVerseBudget)
                {
                    await LoadBatchAsync(batch, version);
                    batch.Clear();
                    batchCount = 0;
                    if (version != loadVersion)
                        return;
                }

                batch.Add(group);
                batchCount += group.VerseCount;
            }

            if (batch.Count > 0)
                await LoadBatchAsync(batch, version);
        }
        finally
        {
            if (version == loadVersion)
            {
                foreach (var group in pending)
                    loadingChapters.Remove(ChapterKey(group.BookId, group.Chapter));
            }
        }
    }

    async Task LoadBatchAsync(List<TopicChapterCountRow> batch, int version)
    {
        if (version != loadVersion || tag is null || batch.Count == 0)
            return;

        var verseRows = await Db.GetVersesForTagAsync(tag.Id, batch);
        if (version != loadVersion)
            return;

        foreach (var group in batch)
            chapterVerses.TryAdd(ChapterKey(group.BookId, group.Chapter), []);

        foreach (var group in verseRows.GroupBy(verse => ChapterKey(verse.BookId, verse.Chapter)))
            chapterVerses[group.Key] = group.ToList();

        RebuildRows();
        StateHasChanged();
    }

    static string ChapterKey(int bookId, int chapter) =>
        bookId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ":"
        + chapter.ToString(System.Globalization.CultureInfo.InvariantCulture);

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
