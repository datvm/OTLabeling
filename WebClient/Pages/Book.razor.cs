using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Book
{
    [Parameter]
    public string Code { get; set; } = "";

    [SupplyParameterFromQuery(Name = "chapter")]
    public string? RequestedChapter { get; set; }

    BibleBookRow? book;
    List<int> chapters = [];
    List<BibleVerseRow>? verses;
    List<BookLine> lines = [];
    int? chapter;
    string? loadedCode;
    string? loadedChapterRequest;
    string? error;
    bool databaseReady;

    protected override async Task OnParametersSetAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        if (loadedCode == Code && loadedChapterRequest == RequestedChapter && book is not null)
            return;

        var sameBook = loadedCode == Code && book is not null && error is null;
        loadedCode = Code;
        loadedChapterRequest = RequestedChapter;
        error = null;

        try
        {
            if (!sameBook)
            {
                book = null;
                verses = null;
                chapters = [];
                book = await Db.GetBookByCodeAsync(Code);
                if (book is null)
                {
                    error = $"No book has code {Code}.";
                    return;
                }

                chapters = (await Db.GetChaptersAsync(book.Id)).ToList();
            }

            var showAll = string.Equals(RequestedChapter, "all", StringComparison.OrdinalIgnoreCase);
            if (showAll)
                chapter = null;
            else if (int.TryParse(RequestedChapter, out var requested) && chapters.Contains(requested))
                chapter = requested;
            else
                chapter = chapters.Count > 0 ? chapters[0] : null;

            verses = null;
            lines = [];
            await LoadVersesAsync();
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    void OnChapterChanged(ChangeEventArgs e)
    {
        if (book is null)
            return;

        var value = e.Value?.ToString();
        var next = string.IsNullOrEmpty(value) ? "all" : value;
        Nav.NavigateTo($"books/{book.Code}?chapter={next}");
    }

    async Task LoadVersesAsync()
    {
        if (book is null)
            return;

        var rows = chapter is int number
            ? await Db.GetVersesAsync(book.Id, number)
            : await Db.GetVersesAsync(book.Id);
        var list = rows.ToList();
        var ids = new List<int>(list.Count);
        foreach (var verse in list)
            ids.Add(verse.Id);

        var chips = await Db.GetTopicChipsByVerseAsync(ids);
        foreach (var verse in list)
        {
            if (chips.TryGetValue(verse.Id, out var verseChips))
                verse.Topics = verseChips;
        }

        lines = BuildLines(list);
        verses = list;
    }

    static List<BookLine> BuildLines(List<BibleVerseRow> list)
    {
        var next = new List<BookLine>(list.Count);
        var chapterNumber = 0;
        foreach (var verse in list)
        {
            if (chapterNumber != verse.Chapter)
            {
                chapterNumber = verse.Chapter;
                next.Add(new BookLine
                {
                    Key = "c" + chapterNumber,
                    Chapter = chapterNumber,
                });
            }

            next.Add(new BookLine
            {
                Key = "v" + verse.Id,
                Verse = verse,
            });
        }

        return next;
    }

    sealed class BookLine
    {
        public string Key { get; init; } = "";
        public int? Chapter { get; init; }
        public BibleVerseRow? Verse { get; init; }
    }

}
