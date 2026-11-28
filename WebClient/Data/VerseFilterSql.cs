using System.Globalization;
using System.Text;

namespace WebClient.Data;

public static class VerseFilterSql
{
    public static string Write(
        TagFilterSelection selection,
        IReadOnlyList<BibleBookRow> books,
        IReadOnlyList<TopicRow> topics)
    {
        var clauses = new List<string>();
        var bookIds = new List<int>();
        foreach (var book in books)
        {
            if (selection.BookIds.Contains(book.Id))
                bookIds.Add(book.Id);
        }

        if (bookIds.Count > 0)
        {
            var idList = string.Join(", ", bookIds.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            clauses.Add("v.BookId IN (" + idList + ")");
        }

        if (selection.TagIds.Count > 0)
        {
            if (selection.MatchAnyTag)
                clauses.Add(TagClause(selection.TagIds));
            else
            {
                foreach (var tagId in selection.TagIds)
                    clauses.Add(TagClause([tagId]));
            }
        }

        foreach (var topic in topics)
        {
            if (!selection.TopicAnswers.TryGetValue(topic.Code, out var answer))
                continue;

            var clause = TopicAnswerSql.Literal("v.Id", topic, answer);
            if (clause is not null)
                clauses.Add(clause);
        }

        var sql = new StringBuilder();
        sql.Append("SELECT DISTINCT v.Id AS VerseId\nFROM BibleVerses v");
        if (clauses.Count == 0)
            return sql.ToString();

        sql.Append("\nWHERE ");
        sql.Append(string.Join("\n  AND ", clauses));
        return sql.ToString();
    }

    static string TagClause(IReadOnlyList<int> tagIds)
    {
        var seeds = new StringBuilder();
        for (var index = 0; index < tagIds.Count; index++)
        {
            if (index > 0)
                seeds.Append('\n');

            seeds.Append("                SELECT ");
            seeds.Append(tagIds[index].ToString(CultureInfo.InvariantCulture));
            if (index == 0)
                seeds.Append(" AS TagId");

            if (index < tagIds.Count - 1)
                seeds.Append("\n                UNION");
        }

        return
            "v.Id IN (\n" +
            "            WITH RECURSIVE Descendants AS (\n" +
            seeds +
            "\n                UNION\n" +
            "                SELECT child.TagId\n" +
            "                FROM VerseTagParents child\n" +
            "                INNER JOIN Descendants parent ON parent.TagId = child.ParentTagId\n" +
            "            )\n" +
            "            SELECT hit.VerseId\n" +
            "            FROM VerseTagMappings hit\n" +
            "            WHERE hit.VerseTagId IN (SELECT TagId FROM Descendants)\n" +
            "        )";
    }

}
