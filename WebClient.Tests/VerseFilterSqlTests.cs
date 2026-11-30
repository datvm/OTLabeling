using WebClient.Data;
using Xunit;

namespace WebClient.Tests;

public sealed class VerseFilterSqlTests
{
    static readonly BibleBookRow Genesis = new() { Id = 1, Code = "GEN", Name = "Genesis" };
    static readonly BibleBookRow Exodus = new() { Id = 2, Code = "EXO", Name = "Exodus" };

    static readonly TopicRow LiteraryForm = new()
    {
        Id = 7,
        Code = "LiteraryForm",
        Title = "Literary form",
        Kind = TopicKinds.Choice,
        Options =
        [
            new TopicOptionRow { Id = 29, TopicId = 7, Text = "Narrative", SortOrder = 0 },
            new TopicOptionRow { Id = 32, TopicId = 7, Text = "Poetry / wisdom", SortOrder = 3 },
        ],
    };

    static readonly TopicRow Israelite = new()
    {
        Id = 1,
        Code = "Israelite",
        Title = "Israelite",
        Kind = TopicKinds.Noul,
    };

    static readonly TopicRow Intensity = new()
    {
        Id = 4,
        Code = "Intensity",
        Title = "Intensity",
        Kind = TopicKinds.Score,
        Options =
        [
            new TopicOptionRow { Id = 9, TopicId = 4, Text = "Low", SortOrder = 0 },
            new TopicOptionRow { Id = 10, TopicId = 4, Text = "High", SortOrder = 2 },
        ],
    };

    [Fact]
    public void Write_NoFilters_SelectsEveryVerse()
    {
        var sql = VerseFilterSql.Write(new TagFilterSelection(), [Genesis], [LiteraryForm]);

        AssertSql("SELECT v.Id AS VerseId\nFROM BibleVerses v", sql);
    }

    [Fact]
    public void Write_LiteraryFormOption_UsesUncorrelatedInSubquery()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["LiteraryForm"] = "Poetry / wisdom";

        var sql = VerseFilterSql.Write(selection, [Genesis], [LiteraryForm]);

        AssertSql(
            """
            SELECT v.Id AS VerseId
            FROM BibleVerses v
            WHERE v.Id IN (
                        SELECT a.VerseId
                        FROM VerseTopicAnswers a
                        INNER JOIN (
                          SELECT VerseId, MAX(CAST(Probability AS REAL)) AS MaxP
                          FROM VerseTopicAnswers
                          WHERE TopicId = 7
                          GROUP BY VerseId
                        ) w ON w.VerseId = a.VerseId
                        WHERE a.TopicId = 7 AND a.OptionId = 32
                          AND CAST(a.Probability AS REAL) = w.MaxP
                    )
            """,
            sql);
        AssertUncorrelated(sql);
        AssertWinnerJoin(sql, 7, 32);
        Assert.DoesNotContain("NOT EXISTS", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SortOrder", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_ChoiceOptions_UseDifferentOptionIds()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["LiteraryForm"] = "Poetry / wisdom";
        var poetry = VerseFilterSql.Write(selection, [], [LiteraryForm]);
        selection.TopicAnswers["LiteraryForm"] = "Narrative";
        var narrative = VerseFilterSql.Write(selection, [], [LiteraryForm]);

        Assert.Contains("a.OptionId = 32", poetry, StringComparison.Ordinal);
        Assert.Contains("a.OptionId = 29", narrative, StringComparison.Ordinal);
        Assert.DoesNotContain("a.OptionId = 29", poetry, StringComparison.Ordinal);
        Assert.DoesNotContain("a.OptionId = 32", narrative, StringComparison.Ordinal);
        AssertWinnerJoin(poetry, 7, 32);
        AssertWinnerJoin(narrative, 7, 29);
    }

    [Fact]
    public void Write_BookTagAndTopic_AndsUncorrelatedGroups()
    {
        var selection = new TagFilterSelection { MatchAnyTag = true };
        selection.BookIds.Add(Genesis.Id);
        selection.BookIds.Add(Exodus.Id);
        selection.TagIds.Add(8);
        selection.TagIds.Add(9);
        selection.TopicAnswers["LiteraryForm"] = "Poetry / wisdom";

        var sql = VerseFilterSql.Write(selection, [Genesis, Exodus], [LiteraryForm]);

        AssertSql(
            """
            SELECT v.Id AS VerseId
            FROM BibleVerses v
            WHERE v.BookId IN (1, 2)
              AND v.Id IN (
                        WITH RECURSIVE Descendants AS (
                            SELECT 8 AS TagId
                            UNION
                            SELECT 9
                            UNION
                            SELECT child.TagId
                            FROM VerseTagParents child
                            INNER JOIN Descendants parent ON parent.TagId = child.ParentTagId
                        )
                        SELECT hit.VerseId
                        FROM VerseTagMappings hit
                        WHERE hit.VerseTagId IN (SELECT TagId FROM Descendants)
                    )
              AND v.Id IN (
                        SELECT a.VerseId
                        FROM VerseTopicAnswers a
                        INNER JOIN (
                          SELECT VerseId, MAX(CAST(Probability AS REAL)) AS MaxP
                          FROM VerseTopicAnswers
                          WHERE TopicId = 7
                          GROUP BY VerseId
                        ) w ON w.VerseId = a.VerseId
                        WHERE a.TopicId = 7 AND a.OptionId = 32
                          AND CAST(a.Probability AS REAL) = w.MaxP
                    )
            """,
            sql);
        AssertUncorrelated(sql);
        AssertWinnerJoin(sql, 7, 32);
        Assert.DoesNotContain("NOT EXISTS", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Write_MatchAllTags_AndsOneInSubqueryPerTag()
    {
        var selection = new TagFilterSelection();
        selection.TagIds.Add(8);
        selection.TagIds.Add(9);

        var sql = VerseFilterSql.Write(selection, [Genesis], []);

        Assert.StartsWith("SELECT v.Id AS VerseId\nFROM BibleVerses v\nWHERE v.Id IN (", sql);
        Assert.Contains("SELECT 8 AS TagId", sql, StringComparison.Ordinal);
        Assert.Contains("SELECT 9 AS TagId", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT 8 AS TagId\n                UNION\n                SELECT 9", sql, StringComparison.Ordinal);
        Assert.Contains("\n  AND v.Id IN (", sql, StringComparison.Ordinal);
        AssertNoCorrelatedExists(sql);
    }

    [Fact]
    public void NoulPredicates_ShareTopicMathCutoffs()
    {
        Assert.Equal(TopicAnswerSql.NoulPredicate("Yes"), "a.OptionId IS NULL AND a.Probability >= " + TopicDisplay.Number(TopicMath.YesAt));
        Assert.Equal(TopicAnswerSql.NoulPredicate("No"), "a.OptionId IS NULL AND a.Probability <= " + TopicDisplay.Number(TopicMath.NoAt));
        Assert.Equal(
            TopicAnswerSql.NoulPredicate("Ambiguous"),
            "a.OptionId IS NULL AND a.Probability > " + TopicDisplay.Number(TopicMath.NoAt)
            + " AND a.Probability < " + TopicDisplay.Number(TopicMath.YesAt));
        Assert.Equal("Yes", TopicMath.NoulLabel(TopicMath.YesAt));
        Assert.Equal("No", TopicMath.NoulLabel(TopicMath.NoAt));
        Assert.Equal("Ambiguous", TopicMath.NoulLabel((TopicMath.NoAt + TopicMath.YesAt) / 2));
        Assert.Contains(TopicAnswerSql.NoulPredicate("Yes")!, VerseIdSql.Note, StringComparison.Ordinal);
        Assert.Contains(">= " + TopicAnswerSql.YesLiteral, VerseIdSql.Note, StringComparison.Ordinal);
        Assert.Contains("<= " + TopicAnswerSql.NoLiteral, VerseIdSql.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_NoulCutoffs_KeepYesNoAmbiguousPredicates()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["Israelite"] = "Yes";
        var yes = VerseFilterSql.Write(selection, [], [Israelite]);
        Assert.Contains("a.TopicId = 1", yes, StringComparison.Ordinal);
        Assert.Contains("a.OptionId IS NULL AND a.Probability >= 0.7", yes, StringComparison.Ordinal);
        Assert.DoesNotContain("INNER JOIN Topics", yes, StringComparison.Ordinal);
        AssertUncorrelated(yes);

        selection.TopicAnswers["Israelite"] = "No";
        var no = VerseFilterSql.Write(selection, [], [Israelite]);
        Assert.Contains("a.OptionId IS NULL AND a.Probability <= 0.3", no, StringComparison.Ordinal);
        AssertUncorrelated(no);

        selection.TopicAnswers["Israelite"] = "Ambiguous";
        var ambiguous = VerseFilterSql.Write(selection, [], [Israelite]);
        Assert.Contains("a.OptionId IS NULL AND a.Probability > 0.3 AND a.Probability < 0.7", ambiguous, StringComparison.Ordinal);
        AssertUncorrelated(ambiguous);
    }

    [Fact]
    public void Write_ScoreOption_UsesGroupedMaxJoin()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["Intensity"] = "High";

        var sql = VerseFilterSql.Write(selection, [], [Intensity]);

        AssertSql(
            """
            SELECT v.Id AS VerseId
            FROM BibleVerses v
            WHERE v.Id IN (
                        SELECT a.VerseId
                        FROM VerseTopicAnswers a
                        INNER JOIN (
                          SELECT VerseId, MAX(CAST(Probability AS REAL)) AS MaxP
                          FROM VerseTopicAnswers
                          WHERE TopicId = 4
                          GROUP BY VerseId
                        ) w ON w.VerseId = a.VerseId
                        WHERE a.TopicId = 4 AND a.OptionId = 10
                          AND CAST(a.Probability AS REAL) = w.MaxP
                    )
            """,
            sql);
        AssertUncorrelated(sql);
        AssertWinnerJoin(sql, 4, 10);
        Assert.DoesNotContain("NOT EXISTS", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("a.Probability >=", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("a.Probability <=", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_ScoreOptions_UseDifferentOptionIds()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["Intensity"] = "High";
        var high = VerseFilterSql.Write(selection, [], [Intensity]);
        selection.TopicAnswers["Intensity"] = "Low";
        var low = VerseFilterSql.Write(selection, [], [Intensity]);

        Assert.Contains("a.OptionId = 10", high, StringComparison.Ordinal);
        Assert.Contains("a.OptionId = 9", low, StringComparison.Ordinal);
        Assert.DoesNotContain("a.OptionId = 9", high, StringComparison.Ordinal);
        Assert.DoesNotContain("a.OptionId = 10", low, StringComparison.Ordinal);
        AssertWinnerJoin(high, 4, 10);
        AssertWinnerJoin(low, 4, 9);
    }

    [Fact]
    public void ApplyQuery_StripsLeftoverOptionRangeFromHelperUrl()
    {
        var selection = new TagFilterSelection();
        var changed = selection.ApplyQuery(
            null,
            null,
            null,
            null,
            ["Intensity:High|>=0.4", "LiteraryForm:Poetry / wisdom|0.4..0.9"],
            [],
            new Dictionary<int, VerseTagRow>(),
            [Intensity, LiteraryForm]);

        Assert.True(changed);
        Assert.Equal("High", selection.TopicAnswers["Intensity"]);
        Assert.Equal("Poetry / wisdom", selection.TopicAnswers["LiteraryForm"]);
        Assert.Equal(
            "analyze?topics=LiteraryForm%3APoetry%20%2F%20wisdom&topics=Intensity%3AHigh",
            selection.Href("analyze", [], [LiteraryForm, Intensity]));
    }

    [Fact]
    public void Write_ScoreOptionRange_IgnoresLeftoverBounds()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["Intensity"] = "High|>=0.4";

        var sql = VerseFilterSql.Write(selection, [], [Intensity]);

        Assert.Contains("a.TopicId = 4", sql, StringComparison.Ordinal);
        Assert.Contains("a.OptionId = 10", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("a.Probability >= 0.4", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("a.Probability >=", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("a.Probability <=", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("NOT EXISTS", sql, StringComparison.OrdinalIgnoreCase);
        AssertWinnerJoin(sql, 4, 10);
        AssertUncorrelated(sql);
    }

    [Fact]
    public void Append_ChoiceOption_RequiresWinner()
    {
        var sql = new System.Text.StringBuilder("SELECT v.Id FROM BibleVerses v WHERE 1 = 1");
        var parameters = new List<object>();
        TopicAnswerSql.Append(
            sql,
            parameters,
            "v.Id",
            new TopicCountConstraint
            {
                TopicId = 7,
                Code = "LiteraryForm",
                Kind = TopicKinds.Choice,
                Answer = "Poetry / wisdom",
                OptionId = 32,
            });

        var text = sql.ToString();
        Assert.DoesNotContain("SortOrder", text, StringComparison.Ordinal);
        Assert.DoesNotContain("NOT EXISTS", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EXISTS (", text, StringComparison.Ordinal);
        Assert.DoesNotContain("INNER JOIN Topics", text, StringComparison.Ordinal);
        Assert.Contains("a.OptionId = ?", text, StringComparison.Ordinal);
        AssertWinnerJoin(text, 7, null);
        Assert.Equal<object>([32], parameters);
    }

    [Fact]
    public void Append_ScoreOption_RequiresWinner()
    {
        var sql = new System.Text.StringBuilder("SELECT v.Id FROM BibleVerses v WHERE 1 = 1");
        var parameters = new List<object>();
        TopicAnswerSql.Append(
            sql,
            parameters,
            "v.Id",
            new TopicCountConstraint
            {
                TopicId = 4,
                Code = "Intensity",
                Kind = TopicKinds.Score,
                Answer = "High",
                OptionId = 10,
            });

        var text = sql.ToString();
        Assert.DoesNotContain("SortOrder", text, StringComparison.Ordinal);
        Assert.DoesNotContain("EXISTS (", text, StringComparison.Ordinal);
        Assert.Contains("a.OptionId = ?", text, StringComparison.Ordinal);
        Assert.DoesNotContain("a.Probability >= ?", text, StringComparison.Ordinal);
        AssertWinnerJoin(text, 4, null);
        Assert.Equal<object>([10], parameters);
    }

    static void AssertSql(string expected, string actual) =>
        Assert.Equal(expected.Replace("\r\n", "\n", StringComparison.Ordinal), actual);

    static void AssertWinnerJoin(string sql, int topicId, int? optionId)
    {
        var id = topicId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("MAX(CAST(Probability AS REAL)) AS MaxP", sql, StringComparison.Ordinal);
        Assert.Contains("GROUP BY VerseId", sql, StringComparison.Ordinal);
        Assert.Contains("CAST(a.Probability AS REAL) = w.MaxP", sql, StringComparison.Ordinal);
        Assert.Contains("WHERE TopicId = " + id, sql, StringComparison.Ordinal);
        Assert.Contains("a.TopicId = " + id, sql, StringComparison.Ordinal);
        if (optionId is int option)
            Assert.Contains("a.OptionId = " + option.ToString(System.Globalization.CultureInfo.InvariantCulture), sql, StringComparison.Ordinal);
        Assert.DoesNotContain("INNER JOIN Topics", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("b.VerseId = a.VerseId", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT MAX(CAST(b.Probability AS REAL))", sql, StringComparison.Ordinal);
    }

    static void AssertUncorrelated(string sql)
    {
        AssertNoCorrelatedExists(sql);
        Assert.Contains("v.Id IN (", sql, StringComparison.Ordinal);
        Assert.Contains("SELECT a.VerseId", sql, StringComparison.Ordinal);
        Assert.Contains("FROM VerseTopicAnswers a", sql, StringComparison.Ordinal);
    }

    static void AssertNoCorrelatedExists(string sql)
    {
        Assert.DoesNotContain("a.VerseId = v.Id", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DISTINCT", sql, StringComparison.OrdinalIgnoreCase);
    }
}
