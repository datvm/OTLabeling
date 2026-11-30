using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using WebClient.Data;

namespace WebClient.Pages;

public partial class Analyze : IAsyncDisposable
{
    const string VegaLiteSchema = "https://vega.github.io/schema/vega-lite/v6.json";
    const string JsonInstructionText =
        "Copy this and give it to an AI together with the JSON from other queries when you want a chart that compares them.";
    const string ExcelInstructionText =
        "Select cell A1 in Excel and paste. If the paste lands in a single column, use Paste with the Text Import option, or Data > Text to Columns, and split on tabs. PercentOfMatches is that row's share of the query result, and PercentOfBook is the matches divided by the verses in that book, testament, or the Bible.";

    static readonly string[] RunColors =
    [
        "#0d6efd",
        "#198754",
        "#b45309",
        "#6f42c1",
        "#dc3545",
        "#0f766e",
        "#be185d",
        "#0369a1",
    ];

    const string OtSliceColor = "#0d6efd";
    const string NtSliceColor = "#fd7e14";

    static readonly JsonWriterOptions PrettyJson = new() { Indented = true };

    readonly TagFilterSelection selection = new();
    readonly List<AnalyzeRun> runs = [];

    const int ChapterVerseBudget = 200;

    Dictionary<int, int> bookTotals = [];
    List<TopicChapterCountRow> chapterCounts = [];
    Dictionary<string, List<TaggedVerseRow>> chapterVerses = [];
    HashSet<string> loadingChapters = [];
    List<AnalyzeListRow> rows = [];
    List<int> bookIds = [];
    List<string> chapterKeys = [];
    HashSet<int> closedBooks = [];
    HashSet<string> openChapters = [];
    AnalyzeRun? selected;
    AnalyzeDocument? summaryView;
    int bibleTotal;
    int otTotal;
    int ntTotal;
    int nextNumber;
    int showVersion;
    int summaryVersion;
    int chartStamp;
    int drawnStamp;
    int vegaStamp;
    int vegaApplied = -1;
    AnalyzeTab resultTab = AnalyzeTab.Chart;
    AnalyzeOutputFormat outputFormat;
    bool queryHelper = true;
    bool running;
    bool listLoading;
    bool summaryLoading;
    bool databaseReady;
    bool filtersReady;
    bool filtersLoading;
    bool totalsReady;
    bool vegaMounted;
    bool vegaCopyReady;
    bool specDirty;
    bool vegaColor;
    string vegaMark = "bar";
    string vegaX = "book";
    string vegaY = "percentOfBook";
    string vegaSpec = "";
    string generatedSpec = "";
    string? vegaDrawnSpec;
    string? vegaRenderedSpec;
    string? summaryJson;
    string? runError;
    string? listError;
    string? summaryError;
    string? filterError;
    string? chartError;
    string? vegaError;
    string? copyMessage;
    string? outputCopyMessage;
    string? builderCopyMessage;
    string? chartCopyMessage;
    string? chartCopyError;
    string? shareCopyMessage;
    IReadOnlyList<string>? appliedQueries;
    List<BookOrderRow> orders = [];
    List<BibleBookRow> orderedBooks = [];
    string selectedOrder = LabelingDatabase.DefaultBookOrderCode;
    string? orderError;
    bool shareAll;

    [SupplyParameterFromQuery(Name = AnalyzeShare.QueryKey)]
    public string[]? RequestedQueries { get; set; }

    string Sql { get; set; } = "";

    string VegaSpecText
    {
        get => vegaSpec;
        set => vegaSpec = value ?? "";
    }

    protected override async Task OnInitializedAsync()
    {
        await Databases.EnsureReadyAsync();
        databaseReady = true;
        if (!Databases.IsOpen)
            return;

        await LoadOrdersAsync();

        if (AnalyzeShare.Queries(RequestedQueries).Count > 0)
            return;

        WriteSql();
        await OnQueryHelperChanged(new() { Value = queryHelper });
    }

    protected override Task OnParametersSetAsync() => ApplyRequestedQueryAsync();

    async Task ApplyRequestedQueryAsync()
    {
        if (!databaseReady || !Databases.IsOpen)
            return;

        var requested = AnalyzeShare.Queries(RequestedQueries);
        if (requested.Count == 0)
        {
            appliedQueries = null;
            return;
        }

        if (AnalyzeShare.Same(appliedQueries, requested))
            return;

        if (running)
            return;

        queryHelper = false;
        ClearSharedRuns();
        appliedQueries = requested;
        foreach (var statement in requested)
        {
            Sql = statement;
            await Run();
            if (runError is not null)
                break;
        }
    }

    void ClearSharedRuns()
    {
        runs.Clear();
        selected = null;
        nextNumber = 0;
        chapterCounts = [];
        chapterVerses = [];
        loadingChapters.Clear();
        rows = [];
        bookIds = [];
        chapterKeys = [];
        closedBooks.Clear();
        openChapters.Clear();
        listLoading = false;
        listError = null;
        ClearSummaryView();
        chartStamp++;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await DrawChartsAsync();
        await DrawVegaAsync();
    }

    async Task DrawChartsAsync()
    {
        if (drawnStamp == chartStamp)
            return;

        drawnStamp = chartStamp;
        var showCharts = resultTab == AnalyzeTab.Chart && selected is not null && runs.Count > 0;
        var hadError = chartError is not null;
        try
        {
            if (!showCharts)
            {
                await Js.InvokeVoidAsync("analyzeCharts.destroyAll");
            }
            else
            {
                await Js.InvokeVoidAsync("analyzeCharts.render", "analyze-scope", ScopeChart());
                await Js.InvokeVoidAsync("analyzeCharts.render", "analyze-scope-coverage", CoverageChart());
                if (BookBars().Count > 0)
                {
                    await Js.InvokeVoidAsync("analyzeCharts.render", "analyze-books-count", BookCountChart());
                    await Js.InvokeVoidAsync("analyzeCharts.render", "analyze-books", BookCoverageChart());
                }
                else
                {
                    await Js.InvokeVoidAsync("analyzeCharts.destroy", "analyze-books-count");
                    await Js.InvokeVoidAsync("analyzeCharts.destroy", "analyze-books");
                }
            }

            if (!hadError)
                return;

            chartError = null;
            StateHasChanged();
        }
        catch (JSDisconnectedException)
        {
        }
        catch (Exception ex)
        {
            chartError = ex.Message;
            StateHasChanged();
        }
    }

    async Task DrawVegaAsync()
    {
        var show = resultTab == AnalyzeTab.Builder && !summaryLoading && summaryView is not null;
        if (!show)
        {
            if (vegaApplied == -1 && !vegaMounted)
                return;

            var wasMounted = vegaMounted;
            vegaMounted = false;
            vegaApplied = -1;
            ForgetRenderedChart();
            if (wasMounted)
                await SafeDestroyVega();
            return;
        }

        if (vegaApplied == vegaStamp)
            return;

        vegaApplied = vegaStamp;
        ForgetRenderedChart();
        try
        {
            if (string.IsNullOrWhiteSpace(vegaDrawnSpec))
            {
                await SafeDestroyVega();
                vegaMounted = false;
                return;
            }

            var renderedSpec = vegaDrawnSpec;
            await Js.InvokeVoidAsync("analyzeVega.render", "analyze-vega-view", renderedSpec);
            vegaMounted = true;
            var enableCopy = vegaDrawnSpec == renderedSpec;
            if (enableCopy)
            {
                vegaRenderedSpec = renderedSpec;
                vegaCopyReady = true;
            }

            if (vegaError is null)
            {
                if (enableCopy)
                    StateHasChanged();
                return;
            }

            vegaError = null;
            StateHasChanged();
        }
        catch (JSDisconnectedException)
        {
        }
        catch (Exception ex)
        {
            vegaMounted = false;
            ForgetRenderedChart();
            vegaError = ex.Message;
            StateHasChanged();
        }
    }

    void ForgetRenderedChart()
    {
        vegaCopyReady = false;
        vegaRenderedSpec = null;
        chartCopyMessage = null;
        chartCopyError = null;
    }

    async Task SafeDestroyVega()
    {
        try
        {
            await Js.InvokeVoidAsync("analyzeVega.destroy");
        }
        catch (JSDisconnectedException)
        {
        }
        catch (JSException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Js.InvokeVoidAsync("analyzeCharts.destroyAll");
            await Js.InvokeVoidAsync("analyzeVega.destroy");
        }
        catch (JSDisconnectedException)
        {
        }
        catch (JSException)
        {
        }
    }

    async Task OnQueryHelperChanged(ChangeEventArgs change)
    {
        queryHelper = change.Value is true;
        if (!queryHelper)
            return;

        if (filtersReady)
        {
            WriteSql();
            return;
        }

        if (filtersLoading)
            return;

        filtersLoading = true;
        filterError = null;
        try
        {
            await Catalog.LoadTagNamesAsync();
            await Catalog.LoadBookNamesAsync();
            await Topics.LoadTitlesAsync();
            filtersReady = true;
            if (queryHelper)
                WriteSql();
        }
        catch (Exception ex)
        {
            filterError = ex.Message;
        }
        finally
        {
            filtersLoading = false;
        }
    }

    async Task LoadOrdersAsync()
    {
        try
        {
            orders = (await Db.GetBookOrdersAsync()).ToList();
            var english = orders.FirstOrDefault(order => order.Code == LabelingDatabase.DefaultBookOrderCode);
            selectedOrder = english?.Code ?? orders.FirstOrDefault()?.Code ?? selectedOrder;
            await ApplyOrderAsync();
            orderError = null;
        }
        catch (Exception ex)
        {
            orderError = ex.Message;
        }
    }

    async Task ApplyOrderAsync()
    {
        await Catalog.LoadBookNamesAsync();
        IReadOnlyList<BibleBookRow> chosen = string.Equals(
            selectedOrder,
            LabelingDatabase.DefaultBookOrderCode,
            StringComparison.OrdinalIgnoreCase)
            ? Catalog.Books
            : await Db.GetBooksAsync(selectedOrder);
        orderedBooks = BookOrderList.WithEnglishNtFallback(chosen, Catalog.Books);
    }

    async Task OnOrderChanged()
    {
        try
        {
            await ApplyOrderAsync();
            orderError = null;
        }
        catch (Exception ex)
        {
            orderError = ex.Message;
            return;
        }

        foreach (var run in runs)
        {
            run.Summary = null;
            run.SummaryJson = null;
        }

        chartStamp++;
        RebuildRows();
        if (UsesSummary(resultTab))
            await ShowSummaryAsync();
    }

    IReadOnlyList<BibleBookRow> ChartBooks()
        => orderedBooks.Count > 0 ? orderedBooks : Catalog.Books;

    string HelperHint() => queryHelper
        ? "Choosing books, tags, or topics writes the VerseId query."
        : "Edit the query, then run it.";

    void OnFilterChanged()
    {
        selection.SyncSelected(Catalog.TagsById);
        selection.RefreshSuggestions(Catalog);
        if (queryHelper)
            WriteSql();
    }

    void OnCleared()
    {
        selection.Clear(Catalog.TagsById);
        OnFilterChanged();
    }

    void WriteSql() => Sql = VerseFilterSql.Write(selection, Catalog.Books, Topics.Topics);

    async Task CopyNote()
    {
        try
        {
            await Js.InvokeVoidAsync("appDb.copyText", VerseIdSql.Note);
            copyMessage = "Copied.";
        }
        catch (Exception ex)
        {
            copyMessage = ex.Message;
        }
    }

    async Task Run()
    {
        if (running)
            return;

        runError = null;
        var statement = Sql;
        var bookFilterIds = CurrentBookFilter();
        var rejection = VerseIdSql.Rejection(statement);
        if (rejection is not null)
        {
            runError = rejection;
            return;
        }

        running = true;
        try
        {
            var counts = await Db.CountMatchingVersesByBookAsync(statement);
            await EnsureVerseTotalsAsync();
            await Catalog.LoadBookNamesAsync();
            RefreshScopeTotals();
            var matchCount = 0;
            foreach (var count in counts.Values)
                matchCount += count;

            var number = ++nextNumber;
            var run = new AnalyzeRun
            {
                Number = number,
                Sql = statement,
                CountsByBook = counts,
                MatchCount = matchCount,
                Color = RunColors[(number - 1) % RunColors.Length],
                BookFilterIds = bookFilterIds,
                TopicIds = HelperTopicIds(),
                TopicCodes = HelperTopicCodes(),
            };
            runs.Add(run);
            chartStamp++;
            await Select(run);
        }
        catch (Exception ex)
        {
            runError = ex.Message;
        }
        finally
        {
            running = false;
        }

        if (!AnalyzeShare.Same(appliedQueries, AnalyzeShare.Queries(RequestedQueries)))
            await ApplyRequestedQueryAsync();
    }

    int[]? CurrentBookFilter()
    {
        if (selection.BookIds.Count == 0)
            return null;

        var ids = new int[selection.BookIds.Count];
        selection.BookIds.CopyTo(ids);
        Array.Sort(ids);
        return ids;
    }

    int[] HelperTopicIds()
    {
        if (selection.TopicAnswers.Count == 0)
            return [];

        var ids = new List<int>();
        foreach (var topic in Topics.Topics)
        {
            if (selection.TopicAnswers.ContainsKey(topic.Code))
                ids.Add(topic.Id);
        }

        return ids.ToArray();
    }

    string[] HelperTopicCodes()
    {
        if (selection.TopicAnswers.Count == 0)
            return [];

        var codes = new string[selection.TopicAnswers.Count];
        var index = 0;
        foreach (var code in selection.TopicAnswers.Keys)
            codes[index++] = code;

        return codes;
    }

    void ShowChartTab()
    {
        if (resultTab == AnalyzeTab.Chart)
            return;

        resultTab = AnalyzeTab.Chart;
        chartStamp++;
    }

    async Task ShowResultTab()
    {
        if (resultTab == AnalyzeTab.Result)
            return;

        resultTab = AnalyzeTab.Result;
        chartStamp++;
        await ShowSelected();
    }

    async Task ShowOutputTab()
    {
        if (resultTab != AnalyzeTab.Output)
        {
            resultTab = AnalyzeTab.Output;
            chartStamp++;
        }
        else if (summaryView is not null || summaryLoading)
        {
            return;
        }

        await ShowSummaryAsync();
    }

    async Task ShowBuilderTab()
    {
        if (resultTab != AnalyzeTab.Builder)
        {
            resultTab = AnalyzeTab.Builder;
            chartStamp++;
        }
        else if (summaryView is not null || summaryLoading)
        {
            return;
        }

        await ShowSummaryAsync();
    }

    void ShowShareTab()
    {
        if (resultTab == AnalyzeTab.Share)
            return;

        resultTab = AnalyzeTab.Share;
        chartStamp++;
        shareCopyMessage = null;
    }

    void SetShareAll(bool all)
    {
        if (shareAll == all)
            return;

        shareAll = all;
        shareCopyMessage = null;
    }

    string ShareHint() => shareAll
        ? "This link runs every query when opened."
        : "This link runs the chosen query when opened.";

    string ShareUrl()
    {
        var sqls = ShareSql();
        return Nav.ToAbsoluteUri(AnalyzeShare.Path(sqls)).AbsoluteUri;
    }

    IReadOnlyList<string> ShareSql()
    {
        if (shareAll)
        {
            var sqls = new string[runs.Count];
            for (var index = 0; index < runs.Count; index++)
                sqls[index] = runs[index].Sql;
            return sqls;
        }

        return selected is null ? [] : [selected.Sql];
    }

    async Task CopyShareUrl()
    {
        try
        {
            await Js.InvokeVoidAsync("appDb.copyText", ShareUrl());
            shareCopyMessage = "Copied.";
        }
        catch (Exception ex)
        {
            shareCopyMessage = ex.Message;
        }
    }

    async Task OnQueryChosen(ChangeEventArgs change)
    {
        if (!int.TryParse(change.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            return;

        await SelectNumber(number);
    }

    static string QueryNumber(int number) => number.ToString(CultureInfo.InvariantCulture);

    void OnOutputFormat(ChangeEventArgs change)
    {
        outputFormat = change.Value?.ToString() switch
        {
            "excel" => AnalyzeOutputFormat.Excel,
            "vega" => AnalyzeOutputFormat.Vega,
            _ => AnalyzeOutputFormat.Json,
        };
        outputCopyMessage = null;
    }

    string OutputInstruction() => outputFormat == AnalyzeOutputFormat.Excel
        ? ExcelInstructionText
        : JsonInstructionText;

    AnalyzeChartSpec ScopeChart()
    {
        var run = selected;
        if (run is null)
        {
            return new AnalyzeChartSpec
            {
                Type = "pie",
                Labels = [],
                Legend = true,
                Series = [],
            };
        }

        var resultTotal = run.MatchCount;
        var slices = new ScopeBar[]
        {
            new()
            {
                Place = "Old Testament",
                Matched = CountInTestament(run, "OT"),
                Total = resultTotal,
            },
            new()
            {
                Place = "New Testament",
                Matched = CountInTestament(run, "NT"),
                Total = resultTotal,
            },
        };
        var labels = new string[slices.Length];
        var data = new double?[slices.Length];
        var matched = new int[slices.Length];
        var totals = new int[slices.Length];
        var places = new string[slices.Length];
        var colors = new[] { OtSliceColor, NtSliceColor };
        for (var index = 0; index < slices.Length; index++)
        {
            var slice = slices[index];
            labels[index] = SliceLabel(slice.Place, slice.Matched, slice.Total);
            matched[index] = slice.Matched;
            totals[index] = slice.Total;
            places[index] = slice.Place;
            data[index] = slice.Matched;
        }

        return new AnalyzeChartSpec
        {
            Type = "pie",
            Labels = labels,
            Legend = true,
            Series =
            [
                new AnalyzeChartSeries
                {
                    Label = run.Label,
                    Data = data,
                    Matched = matched,
                    Totals = totals,
                    Places = places,
                    Colors = colors,
                },
            ],
        };
    }

    AnalyzeChartSpec CoverageChart() => BarSpec(ScopeBars(), 48);

    AnalyzeChartSpec BookCountChart()
    {
        var bars = BookBars();
        var dense = bars.Count > 12;
        return BarSpec(bars, dense ? 8 : 14, dense, countAxis: true, bookTips: true);
    }

    AnalyzeChartSpec BookCoverageChart()
    {
        var bars = BookBars();
        var dense = bars.Count > 12;
        return BarSpec(bars, dense ? 8 : 14, dense, bookTips: true);
    }

    AnalyzeChartSpec BarSpec(IReadOnlyList<ScopeBar> bars, int thickness, bool dense = false, bool countAxis = false, bool bookTips = false)
    {
        var count = bars.Count;
        var labels = new string[count];
        var data = new double?[count];
        var matched = new int[count];
        var totals = new int[count];
        var places = new string[count];
        var testaments = new string[count];
        var colors = new string[count];
        var color = selected?.Color ?? RunColors[0];
        for (var index = 0; index < count; index++)
        {
            var bar = bars[index];
            labels[index] = bar.Place;
            matched[index] = bar.Matched;
            totals[index] = bar.Total;
            places[index] = bar.Place;
            testaments[index] = bar.Testament;
            data[index] = countAxis ? bar.Matched : PercentValue(bar.Matched, bar.Total);
            colors[index] = color;
        }

        return new AnalyzeChartSpec
        {
            Type = "bar",
            Labels = labels,
            Stacked = false,
            Horizontal = false,
            Legend = false,
            MaxBarThickness = thickness,
            Dense = dense,
            CountAxis = countAxis,
            ShareAxis = countAxis,
            BookTips = bookTips,
            ResultTotal = selected?.MatchCount ?? 0,
            OtMatched = selected is null ? 0 : CountInTestament(selected, "OT"),
            NtMatched = selected is null ? 0 : CountInTestament(selected, "NT"),
            Series =
            [
                new AnalyzeChartSeries
                {
                    Label = selected?.Label ?? "Query",
                    Data = data,
                    Matched = matched,
                    Totals = totals,
                    Places = places,
                    Testaments = testaments,
                    Colors = colors,
                },
            ],
        };
    }

    List<ScopeBar> ScopeBars()
    {
        var run = selected;
        if (run is null)
            return [];

        RefreshScopeTotals();
        var bars = new List<ScopeBar>
        {
            new() { Place = "Bible", Matched = run.MatchCount, Total = bibleTotal },
        };
        var side = FilterSide(run);
        if (side != TestamentSide.New)
        {
            bars.Add(new ScopeBar
            {
                Place = "Old Testament",
                Matched = CountInTestament(run, "OT"),
                Total = otTotal,
            });
        }

        if (side != TestamentSide.Old)
        {
            bars.Add(new ScopeBar
            {
                Place = "New Testament",
                Matched = CountInTestament(run, "NT"),
                Total = ntTotal,
            });
        }

        return bars;
    }

    List<ScopeBar> BookBars()
    {
        var run = selected;
        if (run is null)
            return [];

        var seen = new HashSet<int>();
        var bars = new List<ScopeBar>();
        HashSet<int>? filterSet = run.BookFilterIds is { Length: > 0 } ids
            ? new HashSet<int>(ids)
            : null;
        foreach (var book in ChartBooks())
        {
            if (!seen.Add(book.Id))
                continue;

            if (filterSet is not null && !filterSet.Contains(book.Id))
                continue;

            var matches = run.CountIn(book.Id);
            var total = bookTotals.TryGetValue(book.Id, out var verses) ? verses : 0;
            bars.Add(new ScopeBar
            {
                Place = book.Name.Length == 0 ? book.Code : book.Name,
                Matched = matches,
                Total = total,
                Testament = TestamentCode(book.Testament),
            });
        }

        if (filterSet is not null && run.BookFilterIds is not null)
        {
            foreach (var id in run.BookFilterIds)
            {
                if (!seen.Add(id))
                    continue;

                var total = bookTotals.TryGetValue(id, out var verses) ? verses : 0;
                bars.Add(new ScopeBar
                {
                    Place = "Book " + id.ToString(CultureInfo.InvariantCulture),
                    Matched = run.CountIn(id),
                    Total = total,
                });
            }
        }
        else if (filterSet is null)
        {
            foreach (var pair in run.CountsByBook.OrderBy(pair => pair.Key))
            {
                if (pair.Value <= 0 || !seen.Add(pair.Key))
                    continue;

                var total = bookTotals.TryGetValue(pair.Key, out var verses) ? verses : 0;
                bars.Add(new ScopeBar
                {
                    Place = "Book " + pair.Key.ToString(CultureInfo.InvariantCulture),
                    Matched = pair.Value,
                    Total = total,
                });
            }
        }

        return bars;
    }

    string ScopeAria() =>
        "Pie chart of Old Testament versus New Testament as shares of this query's matched verses";

    string CoverageAria()
    {
        var side = selected is null ? TestamentSide.All : FilterSide(selected);
        if (side == TestamentSide.Old)
            return "Percent of the Bible and the Old Testament";
        if (side == TestamentSide.New)
            return "Percent of the Bible and the New Testament";
        return "Percent of the Bible, the Old Testament, and the New Testament";
    }

    string BookCountAria() =>
        "Matched verses by book and each book's share of the result";

    string BookCoverageAria() => "Percent of each book";

    TestamentSide FilterSide(AnalyzeRun run)
    {
        var ids = run.BookFilterIds;
        if (ids is null || ids.Length == 0)
            return TestamentSide.All;

        var old = false;
        var newer = false;
        var other = false;
        var byId = new Dictionary<int, string>();
        foreach (var book in ChartBooks())
            byId.TryAdd(book.Id, book.Testament);

        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var testament))
            {
                other = true;
                continue;
            }

            if (testament == BibleBookRow.OldTestament)
                old = true;
            else if (testament == BibleBookRow.NewTestament)
                newer = true;
            else
                other = true;
        }

        if (other || old == newer)
            return TestamentSide.All;

        return old ? TestamentSide.Old : TestamentSide.New;
    }

    int CountInTestament(AnalyzeRun run, string testament)
    {
        var total = 0;
        var seen = new HashSet<int>();
        foreach (var book in ChartBooks())
        {
            if (!seen.Add(book.Id) || TestamentCode(book.Testament) != testament)
                continue;

            total += run.CountIn(book.Id);
        }

        return total;
    }

    async Task SelectNumber(int number)
    {
        var run = runs.FirstOrDefault(item => item.Number == number);
        if (run is not null)
            await Select(run);
    }

    async Task RemoveNumber(int number)
    {
        var index = runs.FindIndex(item => item.Number == number);
        if (index < 0)
            return;

        var removingSelected = selected?.Number == number;
        runs.RemoveAt(index);
        chartStamp++;
        if (!removingSelected)
            return;

        closedBooks.Clear();
        openChapters.Clear();
        selected = runs.Count == 0 ? null : runs[Math.Min(index, runs.Count - 1)];
        await OnSelectionChangedAsync();
    }

    async Task RemoveSelected()
    {
        if (selected is not null)
            await RemoveNumber(selected.Number);
    }

    async Task Select(AnalyzeRun run)
    {
        if (selected?.Number == run.Number)
        {
            if (resultTab == AnalyzeTab.Result)
                await ShowSelected();
            return;
        }

        closedBooks.Clear();
        openChapters.Clear();
        selected = run;
        if (resultTab == AnalyzeTab.Chart)
            chartStamp++;

        await OnSelectionChangedAsync();
    }

    async Task OnSelectionChangedAsync()
    {
        outputCopyMessage = null;
        builderCopyMessage = null;
        shareCopyMessage = null;
        if (resultTab == AnalyzeTab.Result)
            await ShowSelected();
        else
            BindList(selected);

        if (UsesSummary(resultTab))
            await ShowSummaryAsync();
        else
            ClearSummaryView();
    }

    static bool UsesSummary(AnalyzeTab tab) => tab is AnalyzeTab.Output or AnalyzeTab.Builder;

    void ClearSummaryView()
    {
        summaryVersion++;
        summaryLoading = false;
        summaryError = null;
        summaryView = null;
        summaryJson = null;
    }

    async Task ShowSummaryAsync()
    {
        var version = ++summaryVersion;
        summaryError = null;
        var run = selected;
        if (run?.Summary is { } cached && run.SummaryJson is not null)
        {
            summaryLoading = false;
            summaryView = cached;
            summaryJson = run.SummaryJson;
            SyncVegaSpec();
            return;
        }

        summaryLoading = true;
        summaryView = null;
        summaryJson = null;
        if (!specDirty)
            SyncVegaSpec();

        if (run is null)
        {
            summaryLoading = false;
            return;
        }

        try
        {
            await EnsureVerseTotalsAsync();
            await Catalog.LoadBookNamesAsync();
            if (version != summaryVersion)
                return;

            var places = await Db.GetMatchingVersePlacesAsync(run.Sql);
            if (version != summaryVersion)
                return;

            var doc = BuildDocument(run, places);
            var json = WriteSummary(doc);
            run.Summary = doc;
            run.SummaryJson = json;
            if (version != summaryVersion || selected?.Number != run.Number)
                return;

            summaryLoading = false;
            summaryView = doc;
            summaryJson = json;
            summaryError = null;
            SyncVegaSpec();
        }
        catch (Exception ex)
        {
            if (version != summaryVersion)
                return;

            summaryLoading = false;
            summaryView = null;
            summaryJson = null;
            summaryError = ex.Message;
            if (!specDirty)
                SyncVegaSpec();
        }
    }

    AnalyzeDocument BuildDocument(AnalyzeRun run, IReadOnlyList<VersePlaceRow> places)
    {
        var books = OrderedBooks();
        var otPop = 0;
        var ntPop = 0;
        var biblePop = 0;
        var byId = new Dictionary<int, BookPopulation>();
        foreach (var book in books)
        {
            byId[book.Id] = book;
            biblePop += book.Verses;
            if (book.Testament == "OT")
                otPop += book.Verses;
            else if (book.Testament == "NT")
                ntPop += book.Verses;
        }

        bibleTotal = biblePop;
        otTotal = otPop;
        ntTotal = ntPop;

        var numbersByCode = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var codeById = new Dictionary<int, string>();
        foreach (var place in places)
        {
            if (place.BookCode.Length == 0)
                continue;

            codeById.TryAdd(place.BookId, place.BookCode);
            if (!numbersByCode.TryGetValue(place.BookCode, out var list))
            {
                list = [];
                numbersByCode[place.BookCode] = list;
            }

            list.Add(place.AccumulatedVerseNumber);
        }

        foreach (var list in numbersByCode.Values)
            list.Sort();

        var matchBooks = new List<BookMatch>();
        var matchedCodes = new HashSet<string>(StringComparer.Ordinal);
        var otMatch = 0;
        var ntMatch = 0;
        foreach (var book in books)
        {
            var count = run.CountIn(book.Id);
            if (count <= 0)
                continue;

            matchBooks.Add(new BookMatch { Code = book.Code, Count = count });
            matchedCodes.Add(book.Code);
            if (book.Testament == "OT")
                otMatch += count;
            else if (book.Testament == "NT")
                ntMatch += count;
        }

        foreach (var pair in run.CountsByBook.OrderBy(item => item.Key))
        {
            if (pair.Value <= 0 || byId.ContainsKey(pair.Key))
                continue;
            if (!codeById.TryGetValue(pair.Key, out var code) || code.Length == 0 || !matchedCodes.Add(code))
                continue;

            matchBooks.Add(new BookMatch { Code = code, Count = pair.Value });
        }

        var details = new List<BookDetail>();
        var detailSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var book in books)
        {
            if (!numbersByCode.TryGetValue(book.Code, out var list) || list.Count == 0)
                continue;

            details.Add(new BookDetail { Code = book.Code, Verses = list.ToArray() });
            detailSeen.Add(book.Code);
        }

        foreach (var code in numbersByCode.Keys.OrderBy(code => code, StringComparer.Ordinal))
        {
            if (!detailSeen.Add(code))
                continue;

            var list = numbersByCode[code];
            if (list.Count == 0)
                continue;

            details.Add(new BookDetail { Code = code, Verses = list.ToArray() });
            if (matchedCodes.Add(code))
                matchBooks.Add(new BookMatch { Code = code, Count = list.Count });
        }

        return new AnalyzeDocument
        {
            PopulationOt = otPop,
            PopulationNt = ntPop,
            PopulationBible = biblePop,
            Books = books,
            MatchOt = otMatch,
            MatchNt = ntMatch,
            MatchBible = run.MatchCount,
            MatchBooks = matchBooks,
            Details = details,
        };
    }

    List<BookPopulation> OrderedBooks()
    {
        var seenIds = new HashSet<int>();
        var seenCodes = new HashSet<string>(StringComparer.Ordinal);
        var books = new List<BookPopulation>();
        foreach (var book in ChartBooks())
        {
            if (book.Code.Length == 0 || !seenIds.Add(book.Id) || !seenCodes.Add(book.Code))
                continue;

            var verses = bookTotals.TryGetValue(book.Id, out var count) ? count : 0;
            books.Add(new BookPopulation
            {
                Id = book.Id,
                Code = book.Code,
                Name = book.Name,
                Testament = TestamentCode(book.Testament),
                Verses = verses,
            });
        }

        return books;
    }

    void RefreshScopeTotals()
    {
        var books = OrderedBooks();
        if (books.Count == 0)
            return;

        var bible = 0;
        var ot = 0;
        var nt = 0;
        foreach (var book in books)
        {
            bible += book.Verses;
            if (book.Testament == "OT")
                ot += book.Verses;
            else if (book.Testament == "NT")
                nt += book.Verses;
        }

        bibleTotal = bible;
        otTotal = ot;
        ntTotal = nt;
    }

    static string WriteSummary(AnalyzeDocument doc)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, PrettyJson))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("Population");
            writer.WriteStartObject();
            writer.WriteNumber("OT", doc.PopulationOt);
            writer.WriteNumber("NT", doc.PopulationNt);
            writer.WriteNumber("Bible", doc.PopulationBible);
            writer.WritePropertyName("Books");
            writer.WriteStartObject();
            foreach (var book in doc.Books)
                writer.WriteNumber(book.Code, book.Verses);
            writer.WriteEndObject();
            writer.WriteEndObject();

            writer.WritePropertyName("Matches");
            writer.WriteStartObject();
            writer.WriteNumber("OT", doc.MatchOt);
            writer.WriteNumber("NT", doc.MatchNt);
            writer.WriteNumber("Bible", doc.MatchBible);
            writer.WritePropertyName("Books");
            writer.WriteStartObject();
            foreach (var book in doc.MatchBooks)
                writer.WriteNumber(book.Code, book.Count);
            writer.WriteEndObject();
            writer.WriteEndObject();

            writer.WritePropertyName("Details");
            writer.WriteStartObject();
            foreach (var detail in doc.Details)
            {
                writer.WritePropertyName(detail.Code);
                writer.WriteStartArray();
                foreach (var number in detail.Verses)
                    writer.WriteNumberValue(number);
                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    string? ShownPayload()
    {
        var doc = summaryView;
        var run = selected;
        if (doc is null || run is null || summaryJson is null)
            return null;

        if (outputFormat == AnalyzeOutputFormat.Excel)
            return WriteExcel(doc);

        if (outputFormat == AnalyzeOutputFormat.Vega)
            return WriteExportSpec(doc, run);

        return summaryJson;
    }

    static string WriteExcel(AnalyzeDocument doc)
    {
        var matches = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var book in doc.MatchBooks)
            matches[book.Code] = book.Count;

        var builder = new StringBuilder();
        builder.Append("Scope\tCode\tName\tPopulation\tMatches\tPercentOfBook\tPercentOfMatches\r\n");
        AppendExcelRow(builder, "Bible", "", "", doc.PopulationBible, doc.MatchBible, doc.MatchBible);
        AppendExcelRow(builder, "Old Testament", "OT", "Old Testament", doc.PopulationOt, doc.MatchOt, doc.MatchBible);
        AppendExcelRow(builder, "New Testament", "NT", "New Testament", doc.PopulationNt, doc.MatchNt, doc.MatchBible);
        foreach (var book in doc.Books)
        {
            var count = matches.TryGetValue(book.Code, out var matched) ? matched : 0;
            AppendExcelRow(builder, "Book", book.Code, book.Name, book.Verses, count, doc.MatchBible);
        }

        return builder.ToString();
    }

    static void AppendExcelRow(
        StringBuilder builder,
        string scope,
        string code,
        string name,
        int population,
        int matches,
        int resultTotal)
    {
        builder.Append(ExcelCell(scope));
        builder.Append('\t');
        builder.Append(ExcelCell(code));
        builder.Append('\t');
        builder.Append(ExcelCell(name));
        builder.Append('\t');
        builder.Append(Count(population));
        builder.Append('\t');
        builder.Append(Count(matches));
        builder.Append('\t');
        builder.Append(PercentText(RatioPercent(matches, population)));
        builder.Append('\t');
        builder.Append(PercentText(RatioPercent(matches, resultTotal)));
        builder.Append("\r\n");
    }

    static string ExcelCell(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    async Task CopyOutput()
    {
        var payload = ShownPayload();
        if (payload is null)
            return;

        try
        {
            await Js.InvokeVoidAsync("appDb.copyText", payload);
            outputCopyMessage = "Copied.";
        }
        catch (Exception ex)
        {
            outputCopyMessage = ex.Message;
        }
    }

    string WriteExportSpec(AnalyzeDocument doc, AnalyzeRun run)
    {
        var books = BookRows(doc, run);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, PrettyJson))
        {
            writer.WriteStartObject();
            writer.WriteString("$schema", VegaLiteSchema);
            writer.WritePropertyName("data");
            writer.WriteStartObject();
            writer.WritePropertyName("values");
            WriteVegaRows(writer, books);
            writer.WriteEndObject();
            writer.WritePropertyName("mark");
            writer.WriteStartObject();
            writer.WriteString("type", "bar");
            writer.WriteString("color", run.Color);
            writer.WriteEndObject();
            writer.WritePropertyName("encoding");
            writer.WriteStartObject();
            WriteChannel(writer, "x", "name", "nominal", "Book", true, books.Count > 8);
            WriteChannel(writer, "y", "percentOfMatches", "quantitative", "Percent of result", false, false);
            WriteRatioTooltip(writer);
            writer.WriteEndObject();
            writer.WritePropertyName("width");
            writer.WriteStartObject();
            writer.WriteNumber("step", 36);
            writer.WriteEndObject();
            writer.WriteNumber("height", 280);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    void OnVegaMark(ChangeEventArgs change)
    {
        vegaMark = change.Value?.ToString() == "arc" ? "arc" : "bar";
        SyncVegaSpec();
    }

    void OnVegaX(ChangeEventArgs change)
    {
        vegaX = change.Value?.ToString() == "scope" ? "scope" : "book";
        SyncVegaSpec();
    }

    void OnVegaY(ChangeEventArgs change)
    {
        vegaY = change.Value?.ToString() switch
        {
            "matched" => "matched",
            "percentOfMatches" => "percentOfMatches",
            _ => "percentOfBook",
        };
        SyncVegaSpec();
    }

    void OnVegaColorChanged(ChangeEventArgs change)
    {
        vegaColor = change.Value is true;
        SyncVegaSpec();
    }

    void OnVegaEdited()
    {
        specDirty = vegaSpec != generatedSpec;
        vegaCopyReady = false;
    }

    void ResetVegaFromHelper()
    {
        specDirty = false;
        builderCopyMessage = null;
        SyncVegaSpec();
    }

    void SyncVegaSpec()
    {
        if (specDirty)
            return;

        var next = summaryView is null || selected is null
            ? ""
            : WriteBuilderSpec(summaryView, selected);
        if (next == vegaSpec && next == generatedSpec)
            return;

        vegaSpec = next;
        generatedSpec = next;
        vegaError = null;
        vegaDrawnSpec = null;
        ForgetRenderedChart();
        vegaStamp++;
    }

    string WriteBuilderSpec(AnalyzeDocument doc, AnalyzeRun run)
    {
        var books = BookRows(doc, run);
        var scopes = ScopeRows(doc);
        var useScope = vegaX == "scope";
        var yField = YField();
        var arc = vegaMark == "arc";
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, PrettyJson))
        {
            writer.WriteStartObject();
            writer.WriteString("$schema", VegaLiteSchema);
            writer.WritePropertyName("datasets");
            writer.WriteStartObject();
            writer.WritePropertyName("matches");
            WriteVegaRows(writer, books);
            writer.WritePropertyName("scopes");
            WriteVegaRows(writer, scopes);
            writer.WriteEndObject();
            writer.WritePropertyName("data");
            writer.WriteStartObject();
            writer.WriteString("name", useScope ? "scopes" : "matches");
            writer.WriteEndObject();
            if (arc && useScope)
                WritePartToWholeScopeFilter(writer);
            if (arc || vegaColor)
            {
                writer.WriteString("mark", arc ? "arc" : "bar");
            }
            else
            {
                writer.WritePropertyName("mark");
                writer.WriteStartObject();
                writer.WriteString("type", "bar");
                writer.WriteString("color", run.Color);
                writer.WriteEndObject();
            }

            writer.WritePropertyName("encoding");
            writer.WriteStartObject();
            if (arc)
            {
                WriteChannel(writer, "theta", yField, "quantitative", YTitle(), false, false);
                if (vegaColor)
                    WriteChannel(writer, "color", "testament", "nominal", "Testament", false, false);
                else
                    WriteChannel(writer, "color", "name", "nominal", useScope ? "Scope" : "Book", true, false);
            }
            else
            {
                WriteChannel(writer, "x", "name", "nominal", useScope ? "Scope" : "Book", true, !useScope && books.Count > 8);
                WriteChannel(writer, "y", yField, "quantitative", YTitle(), false, false);
                if (vegaColor)
                    WriteChannel(writer, "color", "testament", "nominal", "Testament", false, false);
            }

            WriteRatioTooltip(writer);
            writer.WriteEndObject();
            writer.WritePropertyName("width");
            if (!arc && !useScope)
            {
                writer.WriteStartObject();
                writer.WriteNumber("step", 36);
                writer.WriteEndObject();
            }
            else
            {
                writer.WriteNumberValue(320);
            }

            writer.WriteNumber("height", arc ? 320 : 280);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    string YField() => vegaY switch
    {
        "matched" => "matched",
        "percentOfMatches" => "percentOfMatches",
        _ => "percentOfBook",
    };

    string YTitle() => vegaY switch
    {
        "matched" => "Matched",
        "percentOfMatches" => "Percent of result",
        _ => "Percent of book",
    };

    List<VegaRow> BookRows(AnalyzeDocument doc, AnalyzeRun run)
    {
        var matches = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var book in doc.MatchBooks)
            matches[book.Code] = book.Count;

        var rows = new List<VegaRow>();
        if (HasBookFilter(run))
        {
            var ids = new HashSet<int>(run.BookFilterIds!);
            foreach (var book in doc.Books)
            {
                if (!ids.Contains(book.Id))
                    continue;

                var matched = matches.TryGetValue(book.Code, out var count) ? count : 0;
                rows.Add(VegaFrom(book, matched, doc.MatchBible));
            }

            return rows;
        }

        foreach (var book in doc.Books)
        {
            if (!matches.TryGetValue(book.Code, out var count) || count <= 0)
                continue;

            rows.Add(VegaFrom(book, count, doc.MatchBible));
        }

        return rows;
    }

    static void WritePartToWholeScopeFilter(Utf8JsonWriter writer)
    {
        writer.WritePropertyName("transform");
        writer.WriteStartArray();
        writer.WriteStartObject();
        writer.WritePropertyName("filter");
        writer.WriteStartObject();
        writer.WriteString("field", "testament");
        writer.WriteBoolean("valid", true);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndArray();
    }

    static List<VegaRow> ScopeRows(AnalyzeDocument doc) =>
    [
        new VegaRow
        {
            Code = "Bible",
            Name = "Bible",
            Testament = "",
            Matched = doc.MatchBible,
            Population = doc.PopulationBible,
            ResultTotal = doc.MatchBible,
        },
        new VegaRow
        {
            Code = "OT",
            Name = "Old Testament",
            Testament = "OT",
            Matched = doc.MatchOt,
            Population = doc.PopulationOt,
            ResultTotal = doc.MatchBible,
        },
        new VegaRow
        {
            Code = "NT",
            Name = "New Testament",
            Testament = "NT",
            Matched = doc.MatchNt,
            Population = doc.PopulationNt,
            ResultTotal = doc.MatchBible,
        },
    ];

    static VegaRow VegaFrom(BookPopulation book, int matched, int resultTotal) => new()
    {
        Code = book.Code,
        Name = book.Name.Length == 0 ? book.Code : book.Name,
        Testament = book.Testament,
        Matched = matched,
        Population = book.Verses,
        ResultTotal = resultTotal,
    };

    static void WriteVegaRows(Utf8JsonWriter writer, IReadOnlyList<VegaRow> rows)
    {
        writer.WriteStartArray();
        foreach (var row in rows)
            WriteVegaRow(writer, row);
        writer.WriteEndArray();
    }

    static void WriteVegaRow(Utf8JsonWriter writer, VegaRow row)
    {
        writer.WriteStartObject();
        writer.WriteString("code", row.Code);
        writer.WriteString("name", row.Name);
        if (row.Testament.Length == 0)
            writer.WriteNull("testament");
        else
            writer.WriteString("testament", row.Testament);
        writer.WriteNumber("matched", row.Matched);
        writer.WriteNumber("population", row.Population);
        writer.WriteNumber("percentOfBook", RatioPercent(row.Matched, row.Population));
        writer.WriteNumber("percentOfMatches", RatioPercent(row.Matched, row.ResultTotal));
        writer.WriteEndObject();
    }

    static void WriteChannel(
        Utf8JsonWriter writer,
        string channel,
        string field,
        string type,
        string title,
        bool keepOrder,
        bool angle)
    {
        writer.WritePropertyName(channel);
        writer.WriteStartObject();
        writer.WriteString("field", field);
        writer.WriteString("type", type);
        writer.WriteString("title", title);
        if (keepOrder)
            writer.WriteNull("sort");
        if (angle)
        {
            writer.WritePropertyName("axis");
            writer.WriteStartObject();
            writer.WriteNumber("labelAngle", -45);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    static void WriteRatioTooltip(Utf8JsonWriter writer)
    {
        writer.WritePropertyName("tooltip");
        writer.WriteStartArray();
        WriteTip(writer, "matched", "Matched", null);
        WriteTip(writer, "percentOfMatches", "Percent of result", ".1f");
        WriteTip(writer, "population", "Population", null);
        WriteTip(writer, "percentOfBook", "Percent of book", ".1f");
        writer.WriteEndArray();
    }

    static void WriteTip(Utf8JsonWriter writer, string field, string title, string? format)
    {
        writer.WriteStartObject();
        writer.WriteString("field", field);
        writer.WriteString("type", "quantitative");
        writer.WriteString("title", title);
        if (format is not null)
            writer.WriteString("format", format);
        writer.WriteEndObject();
    }

    bool CanCopyChart => vegaCopyReady && vegaRenderedSpec is not null && vegaSpec == vegaRenderedSpec;

    void RenderVega()
    {
        builderCopyMessage = null;
        ForgetRenderedChart();
        var text = vegaSpec.Trim();
        if (text.Length == 0)
        {
            vegaError = "Enter a Vega-Lite spec.";
            vegaDrawnSpec = null;
            vegaStamp++;
            return;
        }

        try
        {
            using var parsed = JsonDocument.Parse(text);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            {
                vegaError = "The Vega-Lite spec must be a JSON object.";
                vegaDrawnSpec = null;
                vegaStamp++;
                return;
            }
        }
        catch (JsonException ex)
        {
            vegaError = ex.Message;
            vegaDrawnSpec = null;
            vegaStamp++;
            return;
        }

        vegaError = null;
        vegaDrawnSpec = vegaSpec;
        vegaStamp++;
    }

    async Task CopyChart()
    {
        if (!CanCopyChart)
            return;

        chartCopyMessage = null;
        chartCopyError = null;
        try
        {
            await Js.InvokeVoidAsync("analyzeVega.copy");
            chartCopyMessage = "Copied.";
        }
        catch (JSDisconnectedException)
        {
        }
        catch (Exception ex)
        {
            chartCopyError = ex.Message;
        }
    }

    async Task CopyVegaPrompt()
    {
        try
        {
            await Js.InvokeVoidAsync("appDb.copyText", VegaPrompt());
            builderCopyMessage = "Copied.";
        }
        catch (Exception ex)
        {
            builderCopyMessage = ex.Message;
        }
    }

    string VegaPrompt()
    {
        var builder = new StringBuilder();
        builder.AppendLine("Return only a Vega-Lite JSON spec.");
        builder.AppendLine();
        builder.AppendLine("Dataset matches is one row per book. Dataset scopes is Bible, Old Testament, and New Testament.");
        builder.AppendLine("Bible is the parent total of Old Testament and New Testament. An Arc chart of Scope must omit Bible and use only the testament rows.");
        builder.AppendLine("Fields: code, name, testament (OT, NT, or null for Bible), matched, population, percentOfBook, percentOfMatches.");
        builder.AppendLine("percentOfBook is matches divided by the verses in that row. percentOfMatches is matches divided by all matches in the query.");
        var sample = SampleRowJson();
        if (sample is not null)
        {
            builder.Append("Sample row: ");
            builder.AppendLine(sample);
        }

        builder.AppendLine();
        if (!string.IsNullOrWhiteSpace(vegaSpec))
        {
            builder.AppendLine("Current spec:");
            builder.AppendLine(vegaSpec.Trim());
            builder.AppendLine();
        }

        builder.AppendLine("Type what you want the chart to show on the blank line before you paste.");
        builder.AppendLine();
        return builder.ToString();
    }

    string? SampleRowJson()
    {
        if (summaryView is null || selected is null)
            return null;

        var books = BookRows(summaryView, selected);
        var row = books.Count > 0 ? books[0] : ScopeRows(summaryView)[0];
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteVegaRow(writer, row);

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    async Task ShowSelected()
    {
        var version = ++showVersion;
        listError = null;
        var run = selected;
        if (run is null)
        {
            listLoading = false;
            BindList(null);
            return;
        }

        if (run.ChapterCounts is not null)
        {
            listLoading = false;
            BindList(run);
            return;
        }

        if (run.MatchCount == 0)
        {
            run.ChapterCounts = [];
            listLoading = false;
            BindList(run);
            return;
        }

        listLoading = true;
        BindList(null);
        try
        {
            var loaded = await Db.GetMatchingChapterCountsAsync(run.Sql);
            if (version != showVersion)
                return;

            run.ChapterCounts = loaded.ToList();
            listLoading = false;
            BindList(run);
        }
        catch (Exception ex)
        {
            if (version != showVersion)
                return;

            listLoading = false;
            BindList(null);
            listError = ex.Message;
        }
    }

    void BindList(AnalyzeRun? run)
    {
        if (run?.ChapterCounts is { } counts)
        {
            chapterCounts = counts;
            chapterVerses = run.ChapterVerses;
        }
        else
        {
            chapterCounts = [];
            chapterVerses = [];
        }

        RebuildRows();
    }

    void RebuildRows()
    {
        var counts = RankedChapterCounts(chapterCounts);
        var next = new List<AnalyzeListRow>();
        var nextBookIds = new List<int>();
        var nextChapterKeys = new List<string>();
        var index = 0;
        while (index < counts.Count)
        {
            var book = counts[index];
            var bookStart = index;
            var bookCount = 0;
            while (index < counts.Count && counts[index].BookId == book.BookId)
            {
                bookCount += counts[index].VerseCount;
                index++;
            }

            var bookOpen = !closedBooks.Contains(book.BookId);
            nextBookIds.Add(book.BookId);
            next.Add(new AnalyzeListRow
            {
                Kind = AnalyzeListKind.Book,
                Key = $"b{book.BookId}",
                BookId = book.BookId,
                BookCode = book.BookCode,
                BookName = book.BookName,
                Count = bookCount,
                Open = bookOpen,
            });

            for (var chapterIndex = bookStart; chapterIndex < index; chapterIndex++)
            {
                var chapter = counts[chapterIndex];
                var chapterKey = ChapterKey(chapter.BookId, chapter.Chapter);
                nextChapterKeys.Add(chapterKey);
                if (!bookOpen)
                    continue;

                var chapterOpen = openChapters.Contains(chapterKey);
                next.Add(new AnalyzeListRow
                {
                    Kind = AnalyzeListKind.Chapter,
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
                    next.Add(new AnalyzeListRow
                    {
                        Kind = AnalyzeListKind.Verse,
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

    IReadOnlyList<TopicChapterCountRow> RankedChapterCounts(IReadOnlyList<TopicChapterCountRow> source)
    {
        if (source.Count <= 1)
            return source;

        var rank = new Dictionary<int, int>();
        var books = ChartBooks();
        for (var index = 0; index < books.Count; index++)
            rank.TryAdd(books[index].Id, index);

        return source
            .Select((row, index) => (row, index))
            .OrderBy(item => rank.GetValueOrDefault(item.row.BookId, int.MaxValue))
            .ThenBy(item => item.row.Chapter)
            .ThenBy(item => item.index)
            .Select(item => item.row)
            .ToList();
    }

    static string TagHref(int id) => $"tags/{id}";

    string RunSummary(AnalyzeRun run)
    {
        if (!HasBookFilter(run))
            return Matched(run.MatchCount, bibleTotal, "the Bible");

        return Matched(run.MatchCount, BookFilterTotal(run), "the selected books")
            + ", "
            + Percent(run.MatchCount, bibleTotal)
            + " of the Bible";
    }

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

        var version = showVersion;
        try
        {
            await LoadChapterGroupsAsync([chapter], version);
        }
        catch (Exception ex)
        {
            if (version == showVersion)
                listError = ex.Message;
        }
    }

    async Task ExpandAll()
    {
        var version = showVersion;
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
            if (version == showVersion)
                listError = ex.Message;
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
        var run = selected;
        if (version != showVersion || run is null)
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
                    await LoadBatchAsync(run, batch, version);
                    batch.Clear();
                    batchCount = 0;
                    if (version != showVersion)
                        return;
                }

                batch.Add(group);
                batchCount += group.VerseCount;
            }

            if (batch.Count > 0)
                await LoadBatchAsync(run, batch, version);
        }
        finally
        {
            if (version == showVersion)
            {
                foreach (var group in pending)
                    loadingChapters.Remove(ChapterKey(group.BookId, group.Chapter));
            }
        }
    }

    async Task LoadBatchAsync(AnalyzeRun run, List<TopicChapterCountRow> batch, int version)
    {
        if (version != showVersion || batch.Count == 0)
            return;

        var verseRows = await Db.GetMatchingVersesAsync(run.Sql, batch);
        if (version != showVersion)
            return;

        await ApplyTopicChipsAsync(run, verseRows, version);
        if (version != showVersion)
            return;

        foreach (var group in batch)
            chapterVerses.TryAdd(ChapterKey(group.BookId, group.Chapter), []);

        foreach (var group in verseRows.GroupBy(verse => ChapterKey(verse.BookId, verse.Chapter)))
            chapterVerses[group.Key] = group.ToList();

        RebuildRows();
        StateHasChanged();
    }

    async Task ApplyTopicChipsAsync(AnalyzeRun run, IReadOnlyList<TaggedVerseRow> verseRows, int version)
    {
        if (run.TopicIds.Length == 0 && run.TopicCodes.Length == 0)
        {
            foreach (var verse in verseRows)
                verse.Topics = [];
            return;
        }

        var ids = new List<int>(verseRows.Count);
        foreach (var verse in verseRows)
            ids.Add(verse.VerseId);

        var chips = await Db.GetTopicChipsByVerseAsync(
            ids,
            run.TopicIds.Length > 0 ? run.TopicIds : null,
            run.TopicIds.Length > 0 ? null : run.TopicCodes);
        if (version != showVersion)
            return;

        foreach (var verse in verseRows)
        {
            verse.Topics = chips.TryGetValue(verse.VerseId, out var verseChips)
                ? verseChips
                : [];
        }
    }

    static string ChapterKey(int bookId, int chapter) =>
        bookId.ToString(CultureInfo.InvariantCulture)
        + ":"
        + chapter.ToString(CultureInfo.InvariantCulture);

    async Task EnsureVerseTotalsAsync()
    {
        if (totalsReady)
            return;

        bookTotals = await Db.GetVerseCountsByBookAsync();
        bibleTotal = 0;
        foreach (var count in bookTotals.Values)
            bibleTotal += count;

        totalsReady = true;
    }

    int BookFilterTotal(AnalyzeRun run)
    {
        var ids = run.BookFilterIds;
        if (ids is null || ids.Length == 0)
            return 0;

        var total = 0;
        foreach (var bookId in ids)
        {
            if (bookTotals.TryGetValue(bookId, out var count))
                total += count;
        }

        return total;
    }

    static bool HasBookFilter(AnalyzeRun run) => run.BookFilterIds is { Length: > 0 };

    static string Matched(int count, int total, string ofWhat)
    {
        var versesWord = count == 1
            ? "1 matched verse"
            : count.ToString(CultureInfo.InvariantCulture) + " matched verses";
        return versesWord + ", " + Percent(count, total) + " of " + ofWhat;
    }

    static string Percent(int count, int total)
    {
        var value = total <= 0 ? 0 : count * 100d / total;
        return value.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    static double PercentValue(int count, int total) =>
        total <= 0 ? 0 : count * 100d / total;

    static decimal RatioPercent(int matched, int total)
    {
        if (total <= 0 || matched <= 0)
            return 0.0m;

        return Math.Round(matched * 100m / total, 1, MidpointRounding.AwayFromZero);
    }

    static string PercentText(decimal value) =>
        value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    static string SliceLabel(string place, int matched, int resultTotal) =>
        place + ": " + Count(matched) + " (" + Percent(matched, resultTotal) + ")";

    static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    static string TestamentCode(string testament) => testament switch
    {
        BibleBookRow.OldTestament => "OT",
        BibleBookRow.NewTestament => "NT",
        _ => "",
    };

    sealed class AnalyzeRun
    {
        public int Number { get; init; }
        public string Label => "Query " + Number.ToString(CultureInfo.InvariantCulture);
        public required string Sql { get; init; }
        public required Dictionary<int, int> CountsByBook { get; init; }
        public int MatchCount { get; init; }
        public required string Color { get; init; }
        public int[]? BookFilterIds { get; init; }
        public int[] TopicIds { get; init; } = [];
        public string[] TopicCodes { get; init; } = [];
        public List<TopicChapterCountRow>? ChapterCounts { get; set; }
        public Dictionary<string, List<TaggedVerseRow>> ChapterVerses { get; } = new(StringComparer.Ordinal);
        public AnalyzeDocument? Summary { get; set; }
        public string? SummaryJson { get; set; }

        public int CountIn(int bookId) =>
            CountsByBook.TryGetValue(bookId, out var count) ? count : 0;
    }

    sealed class AnalyzeDocument
    {
        public int PopulationOt { get; init; }
        public int PopulationNt { get; init; }
        public int PopulationBible { get; init; }
        public required IReadOnlyList<BookPopulation> Books { get; init; }
        public int MatchOt { get; init; }
        public int MatchNt { get; init; }
        public int MatchBible { get; init; }
        public required IReadOnlyList<BookMatch> MatchBooks { get; init; }
        public required IReadOnlyList<BookDetail> Details { get; init; }
    }

    sealed class BookPopulation
    {
        public int Id { get; init; }
        public required string Code { get; init; }
        public required string Name { get; init; }
        public required string Testament { get; init; }
        public int Verses { get; init; }
    }

    sealed class BookMatch
    {
        public required string Code { get; init; }
        public int Count { get; init; }
    }

    sealed class BookDetail
    {
        public required string Code { get; init; }
        public required int[] Verses { get; init; }
    }

    sealed class VegaRow
    {
        public required string Code { get; init; }
        public required string Name { get; init; }
        public required string Testament { get; init; }
        public int Matched { get; init; }
        public int Population { get; init; }
        public int ResultTotal { get; init; }
    }

    sealed class AnalyzeChartSpec
    {
        public string Type { get; init; } = "bar";
        public required string[] Labels { get; init; }
        public bool Stacked { get; init; }
        public bool Horizontal { get; init; }
        public bool Legend { get; init; }
        public int MaxBarThickness { get; init; } = 32;
        public bool Dense { get; init; }
        public bool CountAxis { get; init; }
        public bool ShareAxis { get; init; }
        public bool BookTips { get; init; }
        public int ResultTotal { get; init; }
        public int OtMatched { get; init; }
        public int NtMatched { get; init; }
        public required IReadOnlyList<AnalyzeChartSeries> Series { get; init; }
    }

    sealed class AnalyzeChartSeries
    {
        public required string Label { get; init; }
        public required double?[] Data { get; init; }
        public required int[] Matched { get; init; }
        public required int[] Totals { get; init; }
        public required string[] Places { get; init; }
        public string[] Testaments { get; init; } = [];
        public required string[] Colors { get; init; }
    }

    sealed class ScopeBar
    {
        public required string Place { get; init; }
        public int Matched { get; init; }
        public int Total { get; init; }
        public string Testament { get; init; } = "";
    }

    enum AnalyzeTab
    {
        Chart,
        Result,
        Output,
        Builder,
        Share,
    }

    enum AnalyzeOutputFormat
    {
        Json,
        Excel,
        Vega,
    }

    enum TestamentSide
    {
        All,
        Old,
        New,
    }

    enum AnalyzeListKind
    {
        Book,
        Chapter,
        Verse,
    }

    sealed class AnalyzeListRow
    {
        public AnalyzeListKind Kind { get; init; }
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
