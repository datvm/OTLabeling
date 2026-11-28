namespace VerseLabeling.Services;

sealed class CurrentRun
{
    public const string FileName = "current-run.json";
    public const string StatusRunning = "Running";
    public const string StatusCompleted = "Completed";
    public const string StatusFailed = "Failed";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string RunKey { get; set; } = "";
    public string Step { get; set; } = "";
    public string Books { get; set; } = "";
    public string Chapters { get; set; } = "";
    public string Summary { get; set; } = "";
    public string ImmediateContext { get; set; } = "";
    public int Rpm { get; set; }
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public string Status { get; set; } = "";
    public List<CurrentRunTopic> Topics { get; set; } = [];
    public List<CurrentRunChapter> Plan { get; set; } = [];

    public static string PathFor(string directory) =>
        Path.Combine(directory, FileName);

    public static bool Exists(string directory) =>
        File.Exists(PathFor(directory));

    public static CurrentRun? Read(string directory)
    {
        var path = PathFor(directory);
        if (!File.Exists(path))
            return null;

        CurrentRun? run;
        try
        {
            run = JsonSerializer.Deserialize<CurrentRun>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            throw new LabelingException("current-run.json is invalid.");
        }

        if (run is null)
            throw new LabelingException("current-run.json is invalid.");

        run.Validate();
        return run;
    }

    public static CurrentRun Begin(
        string step,
        string chaptersText,
        string summary,
        string immediateContext,
        int rpm,
        string baseUrl,
        string model,
        IReadOnlyList<SelectedChapter> chapters,
        IReadOnlyList<RunTopic> topics)
    {
        var run = new CurrentRun
        {
            RunKey = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            Step = step,
            Books = string.Join(',', chapters.Select(chapter => chapter.Book.Code).Distinct()),
            Chapters = chaptersText,
            Summary = summary,
            ImmediateContext = immediateContext,
            Rpm = rpm,
            BaseUrl = baseUrl,
            Model = model,
            Status = StatusRunning,
            Topics = topics.Select(topic => new CurrentRunTopic
            {
                Code = topic.Code,
                Title = topic.Title,
                Question = topic.Question,
                Note = topic.Note,
                SortOrder = topic.SortOrder,
                Kind = topic.Kind.ToString(),
                Categories = topic.Categories.ToList(),
                Levels = topic.Levels.ToList(),
            }).ToList(),
            Plan = chapters.Select(chapter => new CurrentRunChapter
            {
                Book = chapter.Book.Code,
                Chapter = chapter.Chapter,
                SortOrder = chapter.SortOrder,
            }).ToList(),
        };
        run.Validate();
        return run;
    }

    public List<RunTopic> TopicList()
    {
        if (Topics.Count == 0)
            throw new LabelingException($"Run {RunKey} has no topics.");

        return Topics
            .OrderBy(topic => topic.SortOrder)
            .Select(topic => new RunTopic(
                topic.Code,
                topic.Title,
                topic.Question,
                topic.Note ?? "",
                topic.SortOrder,
                ParseKind(topic),
                topic.Categories ?? [],
                topic.Levels ?? []))
            .ToList();
    }

    public void MarkFilled(string bookCode, int chapter)
    {
        var row = Plan.FirstOrDefault(item =>
            item.Book.Equals(bookCode, StringComparison.OrdinalIgnoreCase) && item.Chapter == chapter);
        if (row is null)
            throw new LabelingException($"Run {RunKey} has no plan for {bookCode} {chapter}.");

        row.Filled = true;
    }

    public void Save(string directory)
    {
        var path = PathFor(directory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions) + "\n");
        File.Move(temp, path, overwrite: true);
    }

    public static void Delete(string directory)
    {
        var path = PathFor(directory);
        if (File.Exists(path))
            File.Delete(path);
    }

    public async Task<List<SelectedChapter>> MissingChaptersAsync(LabelingContext database)
    {
        if (Plan.Count == 0)
            throw new LabelingException($"Run {RunKey} has no chapter plan.");

        var ordered = Plan.OrderBy(row => row.SortOrder).ToList();
        var pending = ordered.Where(row => !row.Filled).ToList();
        if (pending.Count == 0)
            return [];

        var books = await database.BibleBooks.ToListAsync();
        var byCode = books.ToDictionary(book => book.Code, StringComparer.OrdinalIgnoreCase);
        var firstOrder = ordered[0].SortOrder;
        var selected = new List<SelectedChapter>();
        foreach (var plan in pending)
        {
            if (!byCode.TryGetValue(plan.Book, out var book))
                throw new LabelingException($"Run {RunKey} names a missing book.");

            var verses = await database.BibleVerses
                .Where(verse => verse.BookId == book.Id && verse.Chapter == plan.Chapter)
                .OrderBy(verse => verse.VerseNumber)
                .ToListAsync();
            if (verses.Count == 0)
                throw new LabelingException($"Chapter {plan.Chapter} is not in {book.Code}.");

            selected.Add(new SelectedChapter(
                book,
                plan.Chapter,
                verses,
                plan.SortOrder,
                plan.SortOrder == firstOrder));
        }

        return selected;
    }

    void Validate()
    {
        if (string.IsNullOrWhiteSpace(RunKey))
            throw new LabelingException("current-run.json has a blank RunKey.");

        if (string.IsNullOrWhiteSpace(Step))
            throw new LabelingException("current-run.json has a blank Step.");

        if (Status is not (StatusRunning or StatusCompleted or StatusFailed))
            throw new LabelingException("current-run.json has an invalid Status.");

        if (Plan.Count == 0)
            throw new LabelingException("current-run.json has no chapter plan.");

        var orders = new HashSet<int>();
        var chapters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Plan)
        {
            if (string.IsNullOrWhiteSpace(row.Book))
                throw new LabelingException("current-run.json has a blank book.");

            if (row.Chapter < 1)
                throw new LabelingException("current-run.json has an invalid chapter.");

            if (!orders.Add(row.SortOrder))
                throw new LabelingException("current-run.json repeats a chapter order.");

            if (!chapters.Add(row.Book + ":" + row.Chapter))
                throw new LabelingException($"current-run.json repeats {row.Book} {row.Chapter}.");
        }

        var topicOrders = new HashSet<int>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var topic in Topics)
        {
            if (string.IsNullOrWhiteSpace(topic.Code))
                throw new LabelingException("current-run.json has a blank topic code.");

            if (!topicOrders.Add(topic.SortOrder))
                throw new LabelingException("current-run.json repeats a topic order.");

            if (!codes.Add(topic.Code))
                throw new LabelingException($"current-run.json repeats topic '{topic.Code}'.");

            var kind = string.IsNullOrWhiteSpace(topic.Kind) ? "Noul" : topic.Kind;
            if (kind is not ("Noul" or "Score" or "Choice"))
                throw new LabelingException($"current-run.json topic '{topic.Code}' kind is invalid.");

            var levelCount = topic.Levels?.Count ?? 0;
            if (kind == "Score" && levelCount < TopicLimits.MinimumOptions)
                throw new LabelingException($"current-run.json topic '{topic.Code}' needs at least two score levels.");

            if (kind == "Score" && levelCount > TopicLimits.MaximumScoreLevels)
                throw new LabelingException($"current-run.json topic '{topic.Code}' has more than ten score levels.");

            if (kind == "Choice" && (topic.Categories?.Count ?? 0) < TopicLimits.MinimumOptions)
                throw new LabelingException($"current-run.json topic '{topic.Code}' needs at least two categories.");
        }
    }

    static TopicKind ParseKind(CurrentRunTopic topic)
    {
        var kind = string.IsNullOrWhiteSpace(topic.Kind) ? "Noul" : topic.Kind;
        return kind switch
        {
            "Noul" => TopicKind.Noul,
            "Score" => TopicKind.Score,
            "Choice" => TopicKind.Choice,
            _ => throw new LabelingException($"current-run.json topic '{topic.Code}' kind is invalid."),
        };
    }
}

sealed class CurrentRunChapter
{
    public string Book { get; set; } = "";
    public int Chapter { get; set; }
    public int SortOrder { get; set; }
    public bool Filled { get; set; }
}

sealed class CurrentRunTopic
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Question { get; set; } = "";
    public string Note { get; set; } = "";
    public int SortOrder { get; set; }
    public string Kind { get; set; } = "Noul";
    public List<string> Categories { get; set; } = [];
    public List<string> Levels { get; set; } = [];
}
