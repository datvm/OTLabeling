using WebClient.Data;
using Xunit;

namespace WebClient.Tests;

public sealed class AnalyzeQuerySqlTests
{
    const string AllVerses = "SELECT v.Id AS VerseId\nFROM BibleVerses v";

    [Fact]
    public void CountByBook_WrapsVerseIdQueryAndGroups()
    {
        var sql = AnalyzeQuerySql.CountByBook(AllVerses + ";");

        Assert.Contains("GROUP BY v.BookId", sql, StringComparison.Ordinal);
        Assert.Contains("COUNT(*) AS VerseCount", sql, StringComparison.Ordinal);
        Assert.Contains("SELECT DISTINCT q.VerseId AS VerseId", sql, StringComparison.Ordinal);
        Assert.Contains(AllVerses, sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FROM BibleVerses v;", sql, StringComparison.Ordinal);
        Assert.Contains("INNER JOIN BibleVerses v ON v.Id = q.VerseId", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void CountByBook_KeepsWithInsideSubquery()
    {
        var source =
            """
            WITH tagged AS (
                SELECT m.VerseId AS VerseId
                FROM VerseTagMappings m
            )
            SELECT VerseId FROM tagged
            """;

        var sql = AnalyzeQuerySql.CountByBook(source);

        Assert.Contains("WITH tagged AS (", sql, StringComparison.Ordinal);
        Assert.Contains("GROUP BY v.BookId", sql, StringComparison.Ordinal);
        Assert.StartsWith("SELECT v.BookId AS BookId", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ChapterCounts_OrdersByEnglishBookOrder()
    {
        var sql = AnalyzeQuerySql.ChapterCounts(AllVerses);

        Assert.Contains("GROUP BY i.\"Order\", b.Id, b.Code, b.Name, v.Chapter", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY i.\"Order\", v.Chapter", sql, StringComparison.Ordinal);
        Assert.Contains("WHERE o.Code = ?", sql, StringComparison.Ordinal);
        Assert.Contains("COUNT(*) AS VerseCount", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void VersePlaces_ConcatenatesPerBook()
    {
        var sql = AnalyzeQuerySql.VersePlaces(AllVerses);

        Assert.Contains("GROUP_CONCAT(v.AccumulatedVerseNumber) AS VerseNumbers", sql, StringComparison.Ordinal);
        Assert.Contains("GROUP BY v.BookId, b.Code", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("v.Id AS VerseId", sql.Replace(AllVerses, "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void MatchingVerses_FiltersChaptersWithUncorrelatedIn()
    {
        var sql = AnalyzeQuerySql.MatchingVerses(AllVerses, [(1, 1), (40, 5)]);

        Assert.Contains("AND v.Id IN (", sql, StringComparison.Ordinal);
        Assert.Contains("(v.BookId = 1 AND v.Chapter = 1)", sql, StringComparison.Ordinal);
        Assert.Contains("(v.BookId = 40 AND v.Chapter = 5)", sql, StringComparison.Ordinal);
        Assert.Contains("SELECT DISTINCT q.VerseId AS VerseId", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("EXISTS", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ChapterPredicate_Empty_IsFalse()
    {
        Assert.Equal("0", AnalyzeQuerySql.ChapterPredicate([]));
    }

    [Fact]
    public void Body_RejectsBlank()
    {
        Assert.Throws<ArgumentException>(() => AnalyzeQuerySql.Body("   ; ; "));
        Assert.Throws<ArgumentException>(() => AnalyzeQuerySql.Body(""));
    }

    [Fact]
    public void HelperAllVerses_StaysVerseIdOnlyInsideWrap()
    {
        var helper = VerseFilterSql.Write(new TagFilterSelection(), [], []);
        Assert.Equal(AllVerses, helper);

        var sql = AnalyzeQuerySql.CountByBook(helper);
        Assert.Contains("FROM BibleVerses v", sql, StringComparison.Ordinal);
        Assert.Contains("GROUP BY v.BookId", sql, StringComparison.Ordinal);
    }
}
