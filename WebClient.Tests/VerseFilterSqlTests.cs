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
                        INNER JOIN Topics topic ON topic.Id = a.TopicId
                        WHERE topic.Code = 'LiteraryForm'
                          AND topic.Kind = 'Choice'
                          AND a.OptionId = 32
                          AND CAST(a.Probability AS REAL) = (
                            SELECT MAX(CAST(b.Probability AS REAL))
                            FROM VerseTopicAnswers b
                            WHERE b.VerseId = a.VerseId AND b.TopicId = a.TopicId
                          )
                    )
            """,
            sql);
        AssertUncorrelated(sql);
        Assert.Contains("MAX(", sql, StringComparison.OrdinalIgnoreCase);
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
        Assert.Contains("MAX(", poetry, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MAX(", narrative, StringComparison.OrdinalIgnoreCase);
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
                        INNER JOIN Topics topic ON topic.Id = a.TopicId
                        WHERE topic.Code = 'LiteraryForm'
                          AND topic.Kind = 'Choice'
                          AND a.OptionId = 32
                          AND CAST(a.Probability AS REAL) = (
                            SELECT MAX(CAST(b.Probability AS REAL))
                            FROM VerseTopicAnswers b
                            WHERE b.VerseId = a.VerseId AND b.TopicId = a.TopicId
                          )
                    )
            """,
            sql);
        AssertUncorrelated(sql);
        Assert.Contains("MAX(", sql, StringComparison.OrdinalIgnoreCase);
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
    public void Write_NoulCutoffs_KeepYesNoAmbiguousPredicates()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["Israelite"] = "Yes";
        var yes = VerseFilterSql.Write(selection, [], [Israelite]);
        Assert.Contains("topic.Kind = 'Noul'", yes, StringComparison.Ordinal);
        Assert.Contains("a.OptionId IS NULL AND a.Probability >= 0.7", yes, StringComparison.Ordinal);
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
    public void Write_ScoreOption_UsesWinnerMax()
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
                        INNER JOIN Topics topic ON topic.Id = a.TopicId
                        WHERE topic.Code = 'Intensity'
                          AND topic.Kind = 'Score'
                          AND a.OptionId = 10
                          AND CAST(a.Probability AS REAL) = (
                            SELECT MAX(CAST(b.Probability AS REAL))
                            FROM VerseTopicAnswers b
                            WHERE b.VerseId = a.VerseId AND b.TopicId = a.TopicId
                          )
                    )
            """,
            sql);
        AssertUncorrelated(sql);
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
        Assert.Contains("MAX(", high, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MAX(", low, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Write_ScoreOptionRange_KeepsWinnerAndProbabilityBounds()
    {
        var selection = new TagFilterSelection();
        selection.TopicAnswers["Intensity"] = "High|>=0.4";

        var sql = VerseFilterSql.Write(selection, [], [Intensity]);

        Assert.Contains("topic.Kind = 'Score'", sql, StringComparison.Ordinal);
        Assert.Contains("a.OptionId = 10", sql, StringComparison.Ordinal);
        Assert.Contains("MAX(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("a.Probability >= 0.4", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("NOT EXISTS", sql, StringComparison.OrdinalIgnoreCase);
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
                Code = "LiteraryForm",
                Kind = TopicKinds.Choice,
                Answer = "Poetry / wisdom",
                OptionId = 32,
            });

        var text = sql.ToString();
        Assert.Contains("MAX(", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SortOrder", text, StringComparison.Ordinal);
        Assert.DoesNotContain("NOT EXISTS", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("a.OptionId = ?", text, StringComparison.Ordinal);
        Assert.Equal(["LiteraryForm", TopicKinds.Choice, 32], parameters);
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
                Code = "Intensity",
                Kind = TopicKinds.Score,
                Answer = "High",
                OptionId = 10,
                MinProbability = 0.4,
            });

        var text = sql.ToString();
        Assert.Contains("MAX(", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SortOrder", text, StringComparison.Ordinal);
        Assert.Contains("a.OptionId = ?", text, StringComparison.Ordinal);
        Assert.Contains("a.Probability >= ?", text, StringComparison.Ordinal);
        Assert.Equal(["Intensity", TopicKinds.Score, 10, 0.4], parameters);
    }

    static void AssertSql(string expected, string actual) =>
        Assert.Equal(expected.Replace("\r\n", "\n", StringComparison.Ordinal), actual);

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
