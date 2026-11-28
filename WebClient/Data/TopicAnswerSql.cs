using System.Text;

namespace WebClient.Data;

static class TopicAnswerSql
{
    public const string Table = "VerseTopicAnswers";

    public static string Literal(string verseIdColumn, TopicRow topic, string answer)
    {
        var predicate = LiteralPredicate(topic, answer);
        if (predicate is null)
            return "0";

        return
            "EXISTS (\n" +
            "            SELECT 1\n" +
            "            FROM " + Table + " a\n" +
            "            INNER JOIN Topics topic ON topic.Id = a.TopicId\n" +
            "            WHERE a.VerseId = " + verseIdColumn + "\n" +
            "              AND topic.Code = " + SqlString(topic.Code) + "\n" +
            "              AND " + predicate + "\n" +
            "        )";
    }

    public static void Append(
        StringBuilder sql,
        List<object> parameters,
        string verseIdColumn,
        TopicCountConstraint topic)
    {
        sql.Append(" AND EXISTS (SELECT 1 FROM ");
        sql.Append(Table);
        sql.Append(" a INNER JOIN Topics topic ON topic.Id = a.TopicId WHERE a.VerseId = ");
        sql.Append(verseIdColumn);
        sql.Append(" AND topic.Code = ?");
        parameters.Add(topic.Code);
        if (topic.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            if (topic.OptionId is not int optionId)
            {
                sql.Append(" AND 0)");
                return;
            }

            parameters.Add(topic.Kind);
            parameters.Add(optionId);
            sql.Append(" AND topic.Kind = ? AND a.OptionId = ?");
            if (topic.MinProbability is double low)
            {
                parameters.Add(low);
                sql.Append(" AND a.Probability >= ?");
            }

            if (topic.MaxProbability is double high)
            {
                parameters.Add(high);
                sql.Append(" AND a.Probability <= ?");
            }
        }
        else if (topic.Answer == "No")
        {
            sql.Append(" AND topic.Kind = 'Noul' AND a.OptionId IS NULL AND a.Probability <= 0.3");
        }
        else if (topic.Answer == "Ambiguous")
        {
            sql.Append(" AND topic.Kind = 'Noul' AND a.OptionId IS NULL AND a.Probability > 0.3 AND a.Probability < 0.7");
        }
        else if (topic.Answer == "Yes")
        {
            sql.Append(" AND topic.Kind = 'Noul' AND a.OptionId IS NULL AND a.Probability >= 0.7");
        }
        else
        {
            sql.Append(" AND 0");
        }

        sql.Append(')');
    }

    static string? LiteralPredicate(TopicRow topic, string answer)
    {
        if (topic.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            if (!TopicOptionFilter.TryParse(answer, topic, out var option, out var min, out var max) || option is null)
                return null;

            var parts = new List<string>
            {
                "topic.Kind = " + SqlString(topic.Kind),
                "a.OptionId = " + option.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            if (min is double low)
                parts.Add("a.Probability >= " + TopicDisplay.Number(low));

            if (max is double high)
                parts.Add("a.Probability <= " + TopicDisplay.Number(high));

            return string.Join("\n              AND ", parts);
        }

        var cutoff = answer switch
        {
            "No" => "a.OptionId IS NULL AND a.Probability <= 0.3",
            "Ambiguous" => "a.OptionId IS NULL AND a.Probability > 0.3 AND a.Probability < 0.7",
            "Yes" => "a.OptionId IS NULL AND a.Probability >= 0.7",
            _ => null,
        };
        if (cutoff is null)
            return null;

        return "topic.Kind = 'Noul'\n              AND " + cutoff;
    }

    static string SqlString(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
