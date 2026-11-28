using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using WebClient.Components;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Topic
{
    static readonly string[] AnswerChoices = ["Yes", "No", "Ambiguous"];

    [Parameter]
    public string Code { get; set; } = "";

    [SupplyParameterFromQuery(Name = "answer")]
    public string? RequestedAnswer { get; set; }

    [SupplyParameterFromQuery(Name = "option")]
    public string? RequestedOption { get; set; }

    [SupplyParameterFromQuery(Name = "min")]
    public string? RequestedMin { get; set; }

    [SupplyParameterFromQuery(Name = "max")]
    public string? RequestedMax { get; set; }

    const int ChapterVerseBudget = 200;

    TopicRow? topic;
    List<TopicChapterCountRow> chapterCounts = [];
    Dictionary<string, List<TaggedVerseRow>> chapterVerses = [];
    HashSet<string> loadingChapters = [];
    List<TopicListRow> rows = [];
    List<int> bookIds = [];
    List<string> chapterKeys = [];
    HashSet<int> closedBooks = [];
    HashSet<string> openChapters = [];
    TopicVerseQuery activeQuery = new();
    string? loadedCode;
    string answer = "Yes";
    string optionText = "";
    string minText = "";
    string maxText = "";
    string filterKey = "";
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

        var version = loadVersion;
        var requestedCode = Code;
        try
        {
            var sameTopic = loadedCode == requestedCode && topic is not null && error is null;
            if (!sameTopic)
            {
                version = ++loadVersion;
                error = null;
                topic = null;
                ResetVerses();
                var row = await Db.GetTopicByCodeAsync(requestedCode);
                if (version != loadVersion)
                    return;

                if (row is null)
                {
                    error = $"No topic has code {requestedCode}.";
                    loadedCode = null;
                    return;
                }

                topic = row;
                loadedCode = requestedCode;
            }

            var filter = ReadFilter(topic!);
            if (filter.Redirect)
            {
                Nav.NavigateTo("topics/" + Uri.EscapeDataString(requestedCode), replace: true);
                return;
            }

            if (filter.Error is not null)
            {
                error = filter.Error;
                loadedCode = null;
                return;
            }

            if (sameTopic && filterKey == filter.Key)
                return;

            version = ++loadVersion;
            error = null;
            filterKey = filter.Key;
            answer = filter.Answer;
            optionText = filter.Answer;
            minText = filter.MinText;
            maxText = filter.MaxText;
            activeQuery = filter.Query;
            ResetVerses();
            if (!filter.LoadVerses)
                return;

            StateHasChanged();
            await Catalog.LoadAsync();
            if (version != loadVersion)
                return;

            var counts = await Db.GetTopicChapterCountsAsync(topic!.Id, activeQuery);
            if (version != loadVersion)
                return;

            chapterCounts = counts.ToList();
            matchCount = 0;
            foreach (var count in chapterCounts)
                matchCount += count.VerseCount;

            closedBooks = [];
            openChapters = [];
            RebuildRows();
            versesReady = true;
        }
        catch (Exception ex)
        {
            if (version != loadVersion)
                return;

            error = ex.Message;
        }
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

    string EmptyText()
    {
        if (topic?.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            if (minText.Length == 0 && maxText.Length == 0)
                return "No verses have an answer for this topic.";

            return "No verses have this probability for " + optionText + ".";
        }

        return "No verses are " + answer + " for this topic.";
    }

    static string OptionLabel(TopicRow row, int index)
    {
        var option = row.Options[index];
        if (row.Kind == TopicKinds.Score)
            return option.SortOrder.ToString(System.Globalization.CultureInfo.InvariantCulture) + ". " + option.Text;

        return option.Text;
    }

    void Choose(string selected)
    {
        if (selected == answer)
            return;

        var path = "topics/" + Uri.EscapeDataString(Code);
        Nav.NavigateTo(selected == "Yes" ? path : path + "?answer=" + Uri.EscapeDataString(selected));
    }

    void ChooseOption(string selected)
    {
        if (selected == optionText)
            return;

        double? low = minText.Length > 0 && TopicScoreFilter.TryNumber(minText, out var minValue) ? minValue : null;
        double? high = maxText.Length > 0 && TopicScoreFilter.TryNumber(maxText, out var maxValue) ? maxValue : null;
        NavigateOption(selected, low, high);
    }

    void SetProbability(ChangeEventArgs change, bool minimum)
    {
        var text = change.Value?.ToString()?.Trim() ?? "";
        var nextMin = minimum ? text : minText;
        var nextMax = minimum ? maxText : text;
        if (nextMin.Length > 0 && !TopicScoreFilter.TryNumber(nextMin, out _))
            return;

        if (nextMax.Length > 0 && !TopicScoreFilter.TryNumber(nextMax, out _))
            return;

        double? low = null;
        double? high = null;
        if (nextMin.Length > 0 && TopicScoreFilter.TryNumber(nextMin, out var minValue))
            low = minValue;

        if (nextMax.Length > 0 && TopicScoreFilter.TryNumber(nextMax, out var maxValue))
            high = maxValue;

        NavigateOption(optionText, low, high);
    }

    void NavigateOption(string selected, double? low, double? high)
    {
        var path = "topics/" + Uri.EscapeDataString(Code);
        var parts = new List<string>();
        var first = topic is not null && topic.Options.Count > 0 ? topic.Options[0].Text : null;
        if (first is null || !selected.Equals(first, StringComparison.Ordinal))
            parts.Add("option=" + Uri.EscapeDataString(selected));

        if (low is double minNumber)
            parts.Add("min=" + Uri.EscapeDataString(TopicDisplay.Number(minNumber)));

        if (high is double maxNumber)
            parts.Add("max=" + Uri.EscapeDataString(TopicDisplay.Number(maxNumber)));

        var target = parts.Count == 0 ? path : path + "?" + string.Join("&", parts);
        if (string.Equals(Nav.ToBaseRelativePath(Nav.Uri), target, StringComparison.OrdinalIgnoreCase))
            return;

        Nav.NavigateTo(target);
    }

    TopicPageFilter ReadFilter(TopicRow row)
    {
        if (row.Kind is TopicKinds.Score or TopicKinds.Choice)
            return ReadOption(row);

        var selected = string.IsNullOrWhiteSpace(RequestedAnswer) ? "Yes" : RequestedAnswer;
        if (selected is not ("Yes" or "No" or "Ambiguous"))
            return TopicPageFilter.GoBack();

        return new TopicPageFilter
        {
            Key = "noul:" + selected,
            Answer = selected,
            Query = new TopicVerseQuery { Kind = TopicKinds.Noul, Answer = selected },
        };
    }

    TopicPageFilter ReadOption(TopicRow row)
    {
        if (row.Options.Count == 0)
        {
            return new TopicPageFilter
            {
                Key = row.Kind + ":",
                LoadVerses = false,
            };
        }

        var requested = string.IsNullOrWhiteSpace(RequestedOption) ? RequestedAnswer : RequestedOption;
        var selected = string.IsNullOrWhiteSpace(requested) ? row.Options[0].Text : requested;
        var option = row.Options.FirstOrDefault(item =>
            item.Text.Equals(selected, StringComparison.OrdinalIgnoreCase));
        if (option is null)
            return TopicPageFilter.GoBack();

        double? min = null;
        double? max = null;
        var minLabel = "";
        var maxLabel = "";
        if (!string.IsNullOrWhiteSpace(RequestedMin))
        {
            if (!TopicScoreFilter.TryNumber(RequestedMin, out var parsed))
                return TopicPageFilter.Fail("The minimum probability is not a number.");

            min = parsed;
            minLabel = TopicDisplay.Number(parsed);
        }

        if (!string.IsNullOrWhiteSpace(RequestedMax))
        {
            if (!TopicScoreFilter.TryNumber(RequestedMax, out var parsed))
                return TopicPageFilter.Fail("The maximum probability is not a number.");

            max = parsed;
            maxLabel = TopicDisplay.Number(parsed);
        }

        return new TopicPageFilter
        {
            Key = row.Kind + ":" + option.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + minLabel + ":" + maxLabel,
            Answer = option.Text,
            MinText = minLabel,
            MaxText = maxLabel,
            Query = new TopicVerseQuery
            {
                Kind = row.Kind,
                Answer = option.Text,
                OptionId = option.Id,
                MinProbability = min,
                MaxProbability = max,
            },
        };
    }

    sealed class TopicPageFilter
    {
        public bool Redirect { get; init; }
        public string? Error { get; init; }
        public string Key { get; init; } = "";
        public string Answer { get; init; } = "Yes";
        public string MinText { get; init; } = "";
        public string MaxText { get; init; } = "";
        public TopicVerseQuery Query { get; init; } = new();
        public bool LoadVerses { get; init; } = true;

        public static TopicPageFilter GoBack() => new() { Redirect = true };

        public static TopicPageFilter Fail(string message) => new() { Error = message };
    }

    void RebuildRows()
    {
        var next = new List<TopicListRow>();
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
            next.Add(new TopicListRow
            {
                Kind = TopicListKind.Book,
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
                next.Add(new TopicListRow
                {
                    Kind = TopicListKind.Chapter,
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
                    next.Add(new TopicListRow
                    {
                        Kind = TopicListKind.Verse,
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

    async Task LoadChapterGroupsAsync(IReadOnlyList<TopicChapterCountRow> requested, int version)
    {
        if (version != loadVersion || topic is null)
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
        if (version != loadVersion || topic is null || batch.Count == 0)
            return;

        var verseRows = await Db.GetVersesForTopicAsync(topic.Id, activeQuery, batch);
        if (version != loadVersion)
            return;

        var ids = new List<int>(verseRows.Count);
        foreach (var verse in verseRows)
            ids.Add(verse.VerseId);

        var chips = await Db.GetTopicChipsByVerseAsync(ids);
        if (version != loadVersion)
            return;

        foreach (var verse in verseRows)
        {
            if (chips.TryGetValue(verse.VerseId, out var verseChips))
                verse.Topics = verseChips;
        }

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

    enum TopicListKind
    {
        Book,
        Chapter,
        Verse,
    }

    sealed class TopicListRow
    {
        public TopicListKind Kind { get; init; }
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
