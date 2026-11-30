using Microsoft.AspNetCore.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Tag
{
    [Parameter]
    public int Id { get; set; }

    VerseTagRow? tag;
    List<VerseTagRef> parents = [];
    List<TaggedVerseRow>? verses;
    List<TagListRow> rows = [];
    List<int> bookIds = [];
    List<string> chapterKeys = [];
    HashSet<int> closedBooks = [];
    HashSet<string> openChapters = [];
    int loadedId;
    int loadVersion;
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
        verses = null;
        rows = [];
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
        verses = verseRows;
        RebuildRows();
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

    void ToggleChapter(string key)
    {
        if (!openChapters.Add(key))
            openChapters.Remove(key);

        RebuildRows();
    }

    void ExpandAll()
    {
        foreach (var bookId in bookIds)
            closedBooks.Remove(bookId);

        openChapters.Clear();
        foreach (var key in chapterKeys)
            openChapters.Add(key);

        RebuildRows();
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
