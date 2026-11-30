using System.Globalization;

namespace WebClient.Data;

public sealed class BibleBookRow
{
    public const string OldTestament = "Old Testament";
    public const string NewTestament = "New Testament";

    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Testament { get; set; } = "";
    public List<string> Labels { get; set; } = [];
}

public sealed class BookOrderRow
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class BibleChapterRow
{
    public int Chapter { get; set; }
}

public sealed class BibleVerseRow
{
    public int Id { get; set; }
    public int Chapter { get; set; }
    public int VerseNumber { get; set; }
    public string Text { get; set; } = "";
    public int AccumulatedVerseNumber { get; set; }
    public List<List<VerseTagRef>> Tags { get; set; } = [];
    public List<VerseTopicChip> Topics { get; set; } = [];
}

public sealed class VersePlaceRow
{
    public int VerseId { get; set; }
    public int BookId { get; set; }
    public string BookCode { get; set; } = "";
    public int AccumulatedVerseNumber { get; set; }
}

static class TagText
{
    public static bool HideRoot(string? subclassifier) =>
        string.IsNullOrEmpty(subclassifier)
        || subclassifier is "People" or "God" or "Places"
        || subclassifier.Contains('.');
}

public sealed class VerseTagRef
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Subclassifier { get; set; } = "";
    public string Label => TagText.HideRoot(Subclassifier) ? Name : $"{Name} ({Subclassifier})";
}

public sealed class VerseTagParentLink
{
    public int TagId { get; set; }
    public int ParentTagId { get; set; }
}

public sealed class VerseCountRow
{
    public int TagId { get; set; }
    public int VerseCount { get; set; }
}

public sealed class VerseTagRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Subclassifier { get; set; } = "";
    public int VerseCount { get; set; }
    public bool CountKnown { get; set; }
    public string Label => TagText.HideRoot(Subclassifier) ? Name : $"{Name} ({Subclassifier})";
}

public sealed class TaggedVerseRow
{
    public int VerseId { get; set; }
    public int BookId { get; set; }
    public string BookCode { get; set; } = "";
    public string BookName { get; set; } = "";
    public int Chapter { get; set; }
    public int VerseNumber { get; set; }
    public string Text { get; set; } = "";
    public List<List<VerseTagRef>> Tags { get; set; } = [];
    public List<VerseTopicChip> Topics { get; set; } = [];
}

public static class TopicKinds
{
    public const string Noul = "Noul";
    public const string Score = "Score";
    public const string Choice = "Choice";
}

public static class TopicDisplay
{
    public static string Number(double value) =>
        value.ToString("0.################", CultureInfo.InvariantCulture);

    public static string Percent(double probability)
    {
        var percent = probability * 100d;
        return percent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }
}

public sealed class TopicOptionRow
{
    public int Id { get; set; }
    public int TopicId { get; set; }
    public string Text { get; set; } = "";
    public int SortOrder { get; set; }
}

public sealed class TopicProbabilityShare
{
    public int SortOrder { get; set; }
    public string Text { get; set; } = "";
    public double Probability { get; set; }
}

public static class TopicMath
{
    public static string NoulLabel(double probability)
    {
        if (probability >= 0.7)
            return "Yes";

        if (probability <= 0.3)
            return "No";

        return "Ambiguous";
    }

    public static double ExpectedScore(IReadOnlyList<TopicProbabilityShare> rows)
    {
        double sum = 0;
        foreach (var row in rows)
            sum += row.SortOrder * row.Probability;

        return sum;
    }

    public static TopicProbabilityShare? WinningShare(IReadOnlyList<TopicProbabilityShare> rows)
    {
        if (rows.Count == 0)
            return null;

        // Highest Probability. Equal probabilities keep the earlier option (lowest SortOrder).
        var winner = rows[0];
        for (var index = 1; index < rows.Count; index++)
        {
            if (rows[index].Probability > winner.Probability)
                winner = rows[index];
        }

        return winner;
    }

    public static string WinningText(IReadOnlyList<TopicProbabilityShare> rows) =>
        WinningShare(rows)?.Text ?? "";
}

public sealed class TopicRow
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Question { get; set; } = "";
    public string Note { get; set; } = "";
    public string Kind { get; set; } = TopicKinds.Noul;
    public List<TopicOptionRow> Options { get; set; } = [];
}

public sealed class TopicVerseQuery
{
    public string Kind { get; init; } = TopicKinds.Noul;
    public string Answer { get; init; } = "";
    public int? OptionId { get; init; }
    public double? MinProbability { get; init; }
    public double? MaxProbability { get; init; }
}

public sealed class TopicChapterCountRow
{
    public int BookId { get; set; }
    public string BookCode { get; set; } = "";
    public string BookName { get; set; } = "";
    public int Chapter { get; set; }
    public int VerseCount { get; set; }
}

public sealed class VerseTopicChip
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Question { get; set; } = "";
    public string Kind { get; set; } = TopicKinds.Noul;
    public string Answer { get; set; } = "";
    public double? Probability { get; set; }

    public string Label => Kind switch
    {
        TopicKinds.Choice when Answer.Length > 0 => Title + ": " + Answer,
        TopicKinds.Score when Answer.Length > 0 => Title + " " + Answer,
        _ => Title,
    };

    public string Tip
    {
        get
        {
            if (Kind == TopicKinds.Noul && Probability is double probability)
                return Question + " (" + TopicDisplay.Percent(probability) + ")";

            if (Answer.Length > 0 && Kind is TopicKinds.Score or TopicKinds.Choice)
                return Question + " (" + Answer + ")";

            return Question;
        }
    }
}

public sealed class VerseTopicAnswerRow
{
    public int VerseId { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Question { get; set; } = "";
    public string Kind { get; set; } = TopicKinds.Noul;
    public string Answer { get; set; } = "";
    public double? Probability { get; set; }
    public List<TopicProbabilityShare> Probabilities { get; set; } = [];
}
