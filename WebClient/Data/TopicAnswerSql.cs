using System.Globalization;
using System.Text;

namespace WebClient.Data;

public static class TopicAnswerSql
{
    public const string Table = "VerseTopicAnswers";

    // Highest Probability for that verse and topic. Ties can match more than one option.
    public const string WinnerEquals = "CAST(a.Probability AS REAL) = w.MaxP";

    const string LiteralIndent = "            ";

    public static readonly string YesLiteral = TopicDisplay.Number(TopicMath.YesAt);
    public static readonly string NoLiteral = TopicDisplay.Number(TopicMath.NoAt);

    public static string? NoulPredicate(string answer) => answer switch
    {
        "No" => "a.OptionId IS NULL AND a.Probability <= " + NoLiteral,
        "Ambiguous" => "a.OptionId IS NULL AND a.Probability > " + NoLiteral + " AND a.Probability < " + YesLiteral,
        "Yes" => "a.OptionId IS NULL AND a.Probability >= " + YesLiteral,
        _ => null,
    };

    public static string Literal(string verseIdColumn, TopicRow topic, string answer)
    {
        var inner = InnerSelect(topic.Id, topic.Kind, answer, OptionLiteral(topic, answer));
        if (inner is null)
            return "0";

        return verseIdColumn + " IN (\n" + inner + "\n        )";
    }

    public static void Append(
        StringBuilder sql,
        List<object> parameters,
        string verseIdColumn,
        TopicCountConstraint topic)
    {
        var option = topic.Kind is TopicKinds.Score or TopicKinds.Choice
            ? OptionParameters(topic, parameters)
            : null;
        var inner = InnerSelect(topic.TopicId, topic.Kind, topic.Answer, option);
        if (inner is null)
        {
            sql.Append(" AND 0");
            return;
        }

        sql.Append(" AND ").Append(verseIdColumn).Append(" IN (\n");
        sql.Append(inner);
        sql.Append("\n        )");
    }

    public static void AppendWinner(StringBuilder sql) =>
        sql.Append(" AND ").Append(WinnerEquals);

    public static bool UsesWinner(string kind) =>
        kind is TopicKinds.Score or TopicKinds.Choice;

    public static string WinnerJoin(string topicIdSql, string indent = "") =>
        indent + "INNER JOIN (\n" +
        indent + "  SELECT VerseId, MAX(CAST(Probability AS REAL)) AS MaxP\n" +
        indent + "  FROM " + Table + "\n" +
        indent + "  WHERE TopicId = " + topicIdSql + "\n" +
        indent + "  GROUP BY VerseId\n" +
        indent + ") w ON w.VerseId = a.VerseId";

    static string? InnerSelect(int topicId, string kind, string answer, OptionFilter? option)
    {
        var topicIdSql = topicId.ToString(CultureInfo.InvariantCulture);
        if (kind is TopicKinds.Score or TopicKinds.Choice)
        {
            if (option is null)
                return null;

            return
                LiteralIndent + "SELECT a.VerseId\n" +
                LiteralIndent + "FROM " + Table + " a\n" +
                WinnerJoin(topicIdSql, LiteralIndent) + "\n" +
                LiteralIndent + "WHERE a.TopicId = " + topicIdSql +
                " AND a.OptionId = " + option.OptionIdSql + "\n" +
                LiteralIndent + "  AND " + WinnerEquals;
        }

        var cutoff = NoulPredicate(answer);
        if (cutoff is null)
            return null;

        return
            LiteralIndent + "SELECT a.VerseId\n" +
            LiteralIndent + "FROM " + Table + " a\n" +
            LiteralIndent + "WHERE a.TopicId = " + topicIdSql + "\n" +
            LiteralIndent + "  AND " + cutoff;
    }

    static OptionFilter? OptionLiteral(TopicRow topic, string answer)
    {
        if (!TopicOptionFilter.TryParse(answer, topic, out var option) || option is null)
            return null;

        return new OptionFilter(option.Id.ToString(CultureInfo.InvariantCulture));
    }

    static OptionFilter? OptionParameters(TopicCountConstraint topic, List<object> parameters)
    {
        if (topic.OptionId is not int optionId)
            return null;

        parameters.Add(optionId);
        return new OptionFilter("?");
    }

    sealed record OptionFilter(string OptionIdSql);
}
