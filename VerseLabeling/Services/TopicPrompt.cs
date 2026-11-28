using System.Globalization;

namespace VerseLabeling.Services;

static class TopicPrompt
{
    const string Rules = """
        Use only `chapter`, `topics`, and `previous` when this request includes it.
        When `previous` is present, `previous.summarySoFar` is the book summary through the previous chapter, and `previous.immediateContext` is the topic of that chapter.
        Do not add people, nations, places, or events that those texts do not mention.
        Each question names one verse in `chapter` and one topic in `topics`.
        Answer that topic for that verse.
        The topic's question, note, and options are in `topics`.
        A question does not repeat them.
        The named verse must state the fact the question asks about.
        Another verse may identify who or what a word in the named verse refers to.
        That includes a pronoun.
        Another verse does not supply an action, a speech, a promise, a judgment, or an attitude.
        A Yes for one question does not make another question Yes.
        A nation, people, or group counts only when `chapter` or `previous` names it.
        A promise or a blessing is a word from God, or a report of that word.
        A human offer, agreement, marriage proposal, or wish is not that promise.
        Hostility, a threat, conflict, or judgment counts only when the named verse states it.
        An Israelite is a person or group in the line of promise that begins with Abraham in Genesis 12 and continues through Isaac, Jacob, and their descendants.
        Use Israelite only from Genesis 12 onward.
        Before Genesis 12, a person or group is not Israelite and not a non-Israelite.
        Treat Hebrew, children of Israel, house of Jacob, and a similar expression as Israelite when `chapter` or `previous` makes that identification.
        A non-Israelite is a person or group outside that line.
        A foreigner is a non-Israelite.
        A sojourner counts as a foreigner when `chapter` or `previous` places that person outside the Israelite line.
        """;

    public static string Key(int verseNumber, int sortOrder) =>
        "v" + verseNumber.ToString(CultureInfo.InvariantCulture) + "t" + sortOrder.ToString(CultureInfo.InvariantCulture);

    public static TopicRequest Build(
        string? summary,
        string? immediate,
        IReadOnlyList<BibleVerse> verses,
        IReadOnlyList<RunTopic> topics)
    {
        TopicPrevious? previous = null;
        if (summary is not null && immediate is not null)
        {
            previous = new TopicPrevious
            {
                SummarySoFar = summary,
                ImmediateContext = immediate,
            };
        }

        var chapter = new List<TopicVerseLine>(verses.Count);
        var questions = new Dictionary<string, TopicQuestion>(verses.Count * topics.Count);
        foreach (var verse in verses)
        {
            chapter.Add(new TopicVerseLine
            {
                VerseNumber = verse.VerseNumber,
                Text = Flatten(verse.Text),
            });
            var verseText = verse.VerseNumber.ToString(CultureInfo.InvariantCulture);
            foreach (var topic in topics)
            {
                var instruction = "For verse " + verseText + " in `chapter`, answer `topics." + topic.Code + "`.";
                questions[Key(verse.VerseNumber, topic.SortOrder)] = QuestionFor(topic, instruction);
            }
        }

        return new TopicRequest(
            new TopicState
            {
                Rules = Rules,
                Previous = previous,
                Chapter = chapter,
                Topics = Definitions(topics),
            },
            questions);
    }

    static Dictionary<string, TopicDefinition> Definitions(IReadOnlyList<RunTopic> topics)
    {
        var definitions = new Dictionary<string, TopicDefinition>(topics.Count);
        foreach (var topic in topics)
        {
            string[]? options = topic.Kind switch
            {
                TopicKind.Score => topic.Levels.ToArray(),
                TopicKind.Choice => topic.Categories.ToArray(),
                _ => null,
            };
            definitions[topic.Code] = new TopicDefinition
            {
                Title = topic.Title,
                Kind = topic.Kind.ToString(),
                Question = topic.Question,
                Note = topic.Note,
                Options = options,
            };
        }

        return definitions;
    }

    static TopicQuestion QuestionFor(RunTopic topic, string instruction)
    {
        if (topic.Kind == TopicKind.Score)
        {
            return new TopicQuestion
            {
                Type = "score",
                Instructions = instruction,
                Criteria = OptionPointers(topic, topic.Levels.Count),
            };
        }

        if (topic.Kind == TopicKind.Choice)
        {
            var criteria = new Dictionary<string, string>(topic.Categories.Count);
            var pointers = OptionPointers(topic, topic.Categories.Count);
            for (var index = 0; index < pointers.Length; index++)
                criteria[index.ToString(CultureInfo.InvariantCulture)] = pointers[index];

            return new TopicQuestion
            {
                Type = "choice",
                Instructions = instruction,
                Criteria = criteria,
            };
        }

        return new TopicQuestion
        {
            Type = "noul",
            Instructions = instruction,
        };
    }

    static string[] OptionPointers(RunTopic topic, int count)
    {
        var pointers = new string[count];
        for (var index = 0; index < count; index++)
        {
            pointers[index] = "`topics." + topic.Code + ".options["
                + index.ToString(CultureInfo.InvariantCulture) + "]`";
        }

        return pointers;
    }

    static string Flatten(string text) =>
        text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
}

sealed record TopicRequest(TopicState State, Dictionary<string, TopicQuestion> Questions);

sealed class TopicQuestion
{
    public required string Type { get; init; }
    public required string Instructions { get; init; }
    public object? Criteria { get; init; }
}

sealed class TopicState
{
    public required string Rules { get; init; }
    public TopicPrevious? Previous { get; init; }
    public required List<TopicVerseLine> Chapter { get; init; }
    public required Dictionary<string, TopicDefinition> Topics { get; init; }
}

sealed class TopicDefinition
{
    public required string Title { get; init; }
    public required string Kind { get; init; }
    public required string Question { get; init; }
    public required string Note { get; init; }
    public string[]? Options { get; init; }
}

sealed class TopicPrevious
{
    public required string SummarySoFar { get; init; }
    public required string ImmediateContext { get; init; }
}

sealed class TopicVerseLine
{
    public required int VerseNumber { get; init; }
    public required string Text { get; init; }
}
