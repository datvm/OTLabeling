using System.Globalization;

namespace WebClient.Data;

public static class AnalyzeQuerySql
{
    public static string CountByBook(string sql) =>
        $"""
        SELECT v.BookId AS BookId, COUNT(*) AS VerseCount
        FROM (
        {MatchedIds(sql)}
        ) q
        INNER JOIN BibleVerses v ON v.Id = q.VerseId
        GROUP BY v.BookId
        """;

    public static string ChapterCounts(string sql) =>
        $"""
        SELECT b.Id AS BookId, b.Code AS BookCode, b.Name AS BookName,
               v.Chapter AS Chapter, COUNT(*) AS VerseCount
        FROM (
        {MatchedIds(sql)}
        ) q
        INNER JOIN BibleVerses v ON v.Id = q.VerseId
        INNER JOIN BibleBooks b ON b.Id = v.BookId
        INNER JOIN BookOrderItems i ON i.BookId = b.Id
        INNER JOIN BookOrders o ON o.Id = i.BookOrderId
        WHERE o.Code = ?
        GROUP BY i."Order", b.Id, b.Code, b.Name, v.Chapter
        ORDER BY i."Order", v.Chapter
        """;

    public static string VersePlaces(string sql) =>
        $"""
        SELECT v.BookId AS BookId, b.Code AS BookCode,
               GROUP_CONCAT(v.AccumulatedVerseNumber) AS VerseNumbers
        FROM (
        {MatchedIds(sql)}
        ) q
        INNER JOIN BibleVerses v ON v.Id = q.VerseId
        INNER JOIN BibleBooks b ON b.Id = v.BookId
        GROUP BY v.BookId, b.Code
        """;

    public static string MatchingVerses(string sql, IReadOnlyList<(int BookId, int Chapter)> chapters) =>
        $"""
        SELECT i."Order" AS BookOrder,
               b.Id AS BookId, b.Code AS BookCode, b.Name AS BookName,
               v.Id AS VerseId, v.Chapter, v.VerseNumber, v.Text,
               t.Id AS TagId, t.Name AS TagName, t.Subclassifier AS TagSubclassifier
        FROM BibleVerses v
        INNER JOIN BibleBooks b ON b.Id = v.BookId
        INNER JOIN BookOrderItems i ON i.BookId = b.Id
        INNER JOIN BookOrders o ON o.Id = i.BookOrderId
        LEFT JOIN VerseTagMappings m ON m.VerseId = v.Id
        LEFT JOIN VerseTags t ON t.Id = m.VerseTagId
        WHERE o.Code = ?
          AND v.Id IN (
        {MatchedIds(sql)}
          )
          AND ({ChapterPredicate(chapters)})
        ORDER BY i."Order", v.Chapter, v.VerseNumber, m.TagIndex
        """;

    public static string MatchedIds(string sql) =>
        $"""
        SELECT DISTINCT q.VerseId AS VerseId
        FROM (
        {Body(sql)}
        ) q
        """;

    public static string Body(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        var text = sql.Trim();
        while (text.Length > 0 && text[^1] == ';')
            text = text[..^1].TrimEnd();

        if (text.Length == 0)
            throw new ArgumentException("The query is empty.", nameof(sql));

        return text;
    }

    public static string ChapterPredicate(IReadOnlyList<(int BookId, int Chapter)> chapters)
    {
        if (chapters.Count == 0)
            return "0";

        var parts = new string[chapters.Count];
        for (var index = 0; index < chapters.Count; index++)
        {
            var chapter = chapters[index];
            parts[index] =
                "(v.BookId = "
                + chapter.BookId.ToString(CultureInfo.InvariantCulture)
                + " AND v.Chapter = "
                + chapter.Chapter.ToString(CultureInfo.InvariantCulture)
                + ")";
        }

        return string.Join(" OR ", parts);
    }
}
