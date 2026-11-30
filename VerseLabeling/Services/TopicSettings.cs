namespace VerseLabeling.Services;

sealed class TopicSettings
{
    public required string Step { get; init; }
    public required IReadOnlyList<string> BookCodes { get; init; }
    public required string ChaptersText { get; init; }
    public required ChapterRange? Range { get; init; }
    public required string Summary { get; init; }
    public required string ImmediateContext { get; init; }
    public required int Rpm { get; init; }
    public required int RetryDelaySeconds { get; init; }
    public required int Parallelism { get; init; }
    public required string Model { get; init; }
    public required bool ForceNewRun { get; init; }
    public required IReadOnlyList<TopicSpec> Topics { get; init; }

    public static TopicSettings Read(AppConfig config, string configDirectory)
    {
        var jev = config.Jev ?? throw new LabelingException("Jev is missing.");
        var model = jev.Model;
        if (model is null)
            throw new LabelingException("Jev Model is missing.");

        if (string.IsNullOrWhiteSpace(model))
            throw new LabelingException("Jev Model is blank.");

        var labeling = config.VerseLabeling ?? throw new LabelingException("VerseLabeling is missing.");
        var step = RunSettings.Require(labeling.Step, "Step");
        if (step != TopicLabeler.StepName)
            throw new LabelingException($"Step '{step}' has no design file.");

        var forceNewRun = RunSettings.ReadForceNewRun(labeling.ForceNewRun);
        var resume = !forceNewRun && CurrentRun.Exists(configDirectory);
        IReadOnlyList<string> bookCodes;
        string chaptersText;
        ChapterRange? range;
        IReadOnlyList<TopicSpec> topics;
        if (resume)
        {
            bookCodes = [];
            chaptersText = "";
            range = null;
            topics = [];
        }
        else
        {
            bookCodes = RunSettings.ReadBooks(labeling.Books);
            chaptersText = RunSettings.ReadChapters(labeling.Chapters, out range);
            topics = ReadTopics(labeling.Topics);
        }

        return new TopicSettings
        {
            Step = step,
            BookCodes = bookCodes,
            ChaptersText = chaptersText,
            Range = range,
            Summary = RunSettings.NormalizeContext(labeling.Summary),
            ImmediateContext = RunSettings.NormalizeContext(labeling.ImmediateContext),
            Rpm = RunSettings.ReadRpm(labeling.Rpm),
            RetryDelaySeconds = RunSettings.ReadRetryDelay(labeling.RetryDelaySeconds),
            Parallelism = RunSettings.ReadParallelism(labeling.Parallelism),
            Model = model.Trim(),
            ForceNewRun = forceNewRun,
            Topics = topics,
        };
    }

    static IReadOnlyList<TopicSpec> ReadTopics(TopicConfig[]? topics)
    {
        if (topics is null)
            throw new LabelingException("Topics is missing.");

        if (topics.Length == 0)
            throw new LabelingException("Topics is empty.");

        var list = new List<TopicSpec>(topics.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = 1;
        foreach (var topic in topics)
        {
            if (topic is null)
                throw new LabelingException("A topic is missing.");

            var code = RunSettings.Require(topic.Code, "Code");
            var title = BlankAsEmpty(topic.Title);
            var question = BlankAsEmpty(topic.Question);
            if (code.Contains(' ') || code.Contains(',') || code.Contains('\n') || code.Contains('\r'))
                throw new LabelingException($"Topic code '{code}' contains a space or a comma.");

            if (!HasWords(code))
                throw new LabelingException("Code has no words.");

            if (!seen.Add(code))
                throw new LabelingException($"Topic code '{code}' is repeated.");

            var note = topic.Note is null ? null : topic.Note.Trim();
            var kind = ReadKind(topic.Kind, code);
            var categories = ReadNames(topic.Categories, code, "category");
            var levels = ReadNames(topic.Levels, code, "level");
            if (kind is null or TopicKind.Noul)
            {
                if (categories.Count > 0 || levels.Count > 0)
                    throw new LabelingException($"Topic '{code}' is Noul and cannot have categories or levels.");
            }
            else if (kind == TopicKind.Score)
            {
                if (categories.Count > 0)
                    throw new LabelingException($"Topic '{code}' is a Score and cannot have categories.");

                if (levels.Count < TopicLimits.MinimumOptions)
                    throw new LabelingException($"Topic '{code}' needs at least two score levels.");

                if (levels.Count > TopicLimits.MaximumScoreLevels)
                    throw new LabelingException($"Topic '{code}' has more than ten score levels.");
            }
            else
            {
                if (levels.Count > 0)
                    throw new LabelingException($"Topic '{code}' is a Choice and cannot have score levels.");

                if (categories.Count < TopicLimits.MinimumOptions)
                    throw new LabelingException($"Topic '{code}' needs at least two categories.");
            }

            list.Add(new TopicSpec(code, title, question, note, order, kind, categories, levels));
            order++;
        }

        return list;
    }

    static TopicKind? ReadKind(string? kind, string code)
    {
        if (string.IsNullOrWhiteSpace(kind))
            return null;

        return kind.Trim() switch
        {
            "Noul" => TopicKind.Noul,
            "Score" => TopicKind.Score,
            "Choice" => TopicKind.Choice,
            _ => throw new LabelingException($"Topic '{code}' kind '{kind}' is not Noul, Score, or Choice."),
        };
    }

    static IReadOnlyList<string> ReadNames(string[]? values, string code, string field)
    {
        if (values is null || values.Length == 0)
            return [];

        var names = new List<string>(values.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new LabelingException($"Topic '{code}' has a blank {field}.");

            var name = value.Trim();
            if (!seen.Add(name))
                throw new LabelingException($"Topic '{code}' repeats {field} '{name}'.");

            names.Add(name);
        }

        return names;
    }

    static string BlankAsEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : value.Trim();

    static bool HasWords(string text) =>
        text.Any(char.IsLetterOrDigit);
}

static class TopicLimits
{
    public const int MinimumOptions = 2;
    public const int MaximumScoreLevels = 10;
}

sealed record TopicSpec(
    string Code,
    string Title,
    string Question,
    string? Note,
    int SortOrder,
    TopicKind? Kind,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Levels);

sealed record RunTopic(
    string Code,
    string Title,
    string Question,
    string Note,
    int SortOrder,
    TopicKind Kind,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Levels);
