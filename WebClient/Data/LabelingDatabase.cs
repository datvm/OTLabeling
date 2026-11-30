using System.Globalization;
using System.Text;
using Microsoft.JSInterop;

namespace WebClient.Data;

public sealed class LabelingDatabase(IJSRuntime js)
{
    public const string DefaultBookOrderCode = "ENG";

    int active;
    Task? gate;

    public bool IsQuerying => active > 0;

    public event Action? QueryingChanged;

    public Task<IReadOnlyList<BookOrderRow>> GetBookOrdersAsync()
        => QueryAsync<BookOrderRow>("SELECT Id, Code, Name FROM BookOrders ORDER BY Id");

    public async Task<IReadOnlyList<BibleBookRow>> GetBooksAsync(string orderCode)
    {
        var books = await QueryAsync<BibleBookRow>(
            $"""
            SELECT b.Id, b.Code, b.Name, t.Name AS Testament
            FROM BibleBooks b
            INNER JOIN BookOrderItems i ON i.BookId = b.Id
            INNER JOIN BookOrders o ON o.Id = i.BookOrderId
            INNER JOIN BookLabelMappings tm ON tm.BookId = b.Id
            INNER JOIN BookLabels t ON t.Id = tm.BookLabelId
            WHERE o.Code = ? AND t.Name IN ('{BibleBookRow.OldTestament}', '{BibleBookRow.NewTestament}')
            ORDER BY i."Order"
            """,
            orderCode);

        await AttachLabelsAsync(books);
        return books;
    }

    public async Task<BibleBookRow?> GetBookByCodeAsync(string code)
    {
        var rows = await QueryAsync<BibleBookRow>(
            "SELECT Id, Code, Name FROM BibleBooks WHERE Code = ? COLLATE NOCASE LIMIT 1",
            code);
        var book = rows.FirstOrDefault();
        if (book is not null)
            await AttachLabelsAsync([book]);

        return book;
    }

    public async Task<IReadOnlyList<int>> GetChaptersAsync(int bookId)
    {
        var rows = await QueryAsync<BibleChapterRow>(
            "SELECT DISTINCT Chapter FROM BibleVerses WHERE BookId = ? ORDER BY Chapter",
            bookId);
        return rows.Select(row => row.Chapter).ToList();
    }

    public async Task<IReadOnlyList<BibleVerseRow>> GetVersesAsync(int bookId)
    {
        var verses = await QueryAsync<BibleVerseRow>(
            """
            SELECT Id, Chapter, VerseNumber, Text, AccumulatedVerseNumber
            FROM BibleVerses
            WHERE BookId = ?
            ORDER BY Chapter, VerseNumber
            """,
            bookId);
        await AttachVerseTagsAsync(bookId, null, verses);
        return verses;
    }

    public async Task<IReadOnlyList<BibleVerseRow>> GetVersesAsync(int bookId, int chapter)
    {
        var verses = await QueryAsync<BibleVerseRow>(
            """
            SELECT Id, Chapter, VerseNumber, Text, AccumulatedVerseNumber
            FROM BibleVerses
            WHERE BookId = ? AND Chapter = ?
            ORDER BY VerseNumber
            """,
            bookId,
            chapter);
        await AttachVerseTagsAsync(bookId, chapter, verses);
        return verses;
    }

    public Task<IReadOnlyList<VerseTagRow>> GetVerseTagsAsync()
        => QueryAsync<VerseTagRow>(
            """
            SELECT Id, Name, Subclassifier, 0 AS VerseCount
            FROM VerseTags
            ORDER BY Name, Subclassifier
            """);

    public async Task<VerseTagRow?> GetVerseTagAsync(int id)
    {
        var rows = await QueryAsync<VerseTagRow>(
            """
            SELECT Id, Name, Subclassifier, 0 AS VerseCount
            FROM VerseTags
            WHERE Id = ?
            """,
            id);
        return rows.FirstOrDefault();
    }

    public async Task<int> CountMatchingVersesAsync(TagCountFilter filter)
    {
        var parameters = new List<object>();
        var sql = new StringBuilder();
        sql.Append(
            """
            SELECT COUNT(DISTINCT m.VerseId) AS VerseCount
            FROM VerseTagMappings m
            INNER JOIN BibleVerses v ON v.Id = m.VerseId
            WHERE 1 = 1
            """);
        AppendVerseFilter(sql, parameters, filter);
        var rows = await QueryAsync<VerseCountRow>(sql.ToString(), parameters.ToArray());
        return rows.Count == 0 ? 0 : rows[0].VerseCount;
    }

    public async Task<Dictionary<int, int>> CountDirectVersesAsync(
        IReadOnlyCollection<int> tagIds,
        TagCountFilter filter)
    {
        if (tagIds.Count == 0)
            return [];

        var parameters = new List<object>();
        var marks = AddMarks(tagIds, parameters);
        var sql = new StringBuilder();
        sql.Append(
            """
            SELECT m.VerseTagId AS TagId, COUNT(DISTINCT m.VerseId) AS VerseCount
            FROM VerseTagMappings m
            INNER JOIN BibleVerses v ON v.Id = m.VerseId
            WHERE m.VerseTagId IN (
            """);
        sql.Append(marks);
        sql.Append(')');
        AppendVerseFilter(sql, parameters, filter);
        sql.Append(" GROUP BY m.VerseTagId");
        var rows = await QueryAsync<VerseCountRow>(sql.ToString(), parameters.ToArray());
        return rows.ToDictionary(row => row.TagId, row => row.VerseCount);
    }

    public Task<IReadOnlyList<VerseTagParentLink>> GetVerseTagParentLinksAsync()
        => QueryAsync<VerseTagParentLink>(
            """
            SELECT link.TagId, link.ParentTagId
            FROM VerseTagParents link
            """);

    public Task<IReadOnlyList<VerseTagRef>> GetVerseTagParentsAsync(int tagId)
        => QueryAsync<VerseTagRef>(
            """
            SELECT p.Id, p.Name, p.Subclassifier
            FROM VerseTagParents link
            INNER JOIN VerseTags p ON p.Id = link.ParentTagId
            WHERE link.TagId = ?
            ORDER BY p.Name
            """,
            tagId);

    public Task<IReadOnlyList<TopicChapterCountRow>> GetTagChapterCountsAsync(int tagId)
        => QueryAsync<TopicChapterCountRow>(
            $"""
            {TagDescendantsCte}
            SELECT b.Id AS BookId, b.Code AS BookCode, b.Name AS BookName,
                   v.Chapter AS Chapter, COUNT(*) AS VerseCount
            FROM BibleVerses v
            INNER JOIN BibleBooks b ON b.Id = v.BookId
            INNER JOIN BookOrderItems i ON i.BookId = b.Id
            INNER JOIN BookOrders o ON o.Id = i.BookOrderId
            WHERE o.Code = ?
              AND v.Id IN (
                  SELECT mapping.VerseId
                  FROM VerseTagMappings mapping
                  WHERE mapping.VerseTagId IN (SELECT TagId FROM Descendants)
              )
            GROUP BY i."Order", b.Id, b.Code, b.Name, v.Chapter
            ORDER BY i."Order", v.Chapter
            """,
            tagId,
            DefaultBookOrderCode);

    public async Task<IReadOnlyList<TaggedVerseRow>> GetVersesForTagAsync(
        int tagId,
        IReadOnlyList<TopicChapterCountRow> chapters)
    {
        if (chapters.Count == 0)
            return [];

        var parameters = new List<object> { tagId, DefaultBookOrderCode };
        var chapterSql = AndChapters(chapters, parameters);
        var rows = await QueryAsync<VerseIdLinkRow>(
            $"""
            {TagDescendantsCte}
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
                  SELECT mapping.VerseId
                  FROM VerseTagMappings mapping
                  WHERE mapping.VerseTagId IN (SELECT TagId FROM Descendants)
              ){chapterSql}
            ORDER BY i."Order", v.Chapter, v.VerseNumber, m.TagIndex
            """,
            parameters.ToArray());

        return await ToTaggedVersesAsync(rows);
    }

    public async Task<IReadOnlyList<TopicRow>> GetTopicsAsync()
    {
        var topics = await QueryAsync<TopicRow>(
            """
            SELECT Id, Code, Title, Question, Note, Kind
            FROM Topics
            ORDER BY Id
            """);
        await AttachOptionsAsync(topics);
        return topics;
    }

    public async Task<TopicRow?> GetTopicByCodeAsync(string code)
    {
        var rows = await QueryAsync<TopicRow>(
            """
            SELECT Id, Code, Title, Question, Note, Kind
            FROM Topics
            WHERE Code = ?
            """,
            code);
        var topic = rows.FirstOrDefault();
        if (topic is null)
            return null;

        await AttachOptionsAsync([topic]);
        return topic;
    }

    public async Task<Dictionary<int, List<VerseTopicChip>>> GetTopicChipsByVerseAsync(
        IReadOnlyList<int> verseIds,
        IReadOnlyList<int>? topicIds = null,
        IReadOnlyList<string>? topicCodes = null)
    {
        var chipsByVerse = new Dictionary<int, List<VerseTopicChip>>();
        if (verseIds.Count == 0)
            return chipsByVerse;

        if (topicIds is { Count: 0 } || topicCodes is { Count: 0 })
            return chipsByVerse;

        foreach (var batch in verseIds.Chunk(VerseBatch))
        {
            var parameters = new List<object>();
            AddMarks(batch, parameters);
            var values = string.Join(",", Enumerable.Repeat("(?)", batch.Length));
            var topicFilter = TopicChipFilter(topicIds, topicCodes, parameters);
            var rows = await QueryAsync<TopicProbabilitySqlRow>(
                "WITH ids(VerseId) AS (VALUES " + values + ")\n"
                + ProbabilityRowsSql(
                    " AND a.VerseId IN (SELECT VerseId FROM ids)" + topicFilter,
                    $"""
                     AND (
                            (t.Kind = 'Noul' AND a.OptionId IS NULL AND a.Probability > {TopicAnswerSql.NoLiteral})
                            OR (t.Kind <> 'Noul' AND a.OptionId IS NOT NULL)
                         )
                    """),
                parameters.ToArray());

            foreach (var row in AggregateAnswers(rows))
            {
                if (row.Kind is TopicKinds.Score or TopicKinds.Choice && row.Answer.Length == 0)
                    continue;

                if (!chipsByVerse.TryGetValue(row.VerseId, out var chips))
                {
                    chips = [];
                    chipsByVerse.Add(row.VerseId, chips);
                }

                chips.Add(ChipFrom(row));
            }
        }

        return chipsByVerse;
    }

    static string TopicChipFilter(
        IReadOnlyList<int>? topicIds,
        IReadOnlyList<string>? topicCodes,
        List<object> parameters)
    {
        if (topicIds is { Count: > 0 })
            return " AND a.TopicId IN (" + AddMarks(topicIds, parameters) + ")";

        if (topicCodes is not { Count: > 0 })
            return "";

        foreach (var code in topicCodes)
            parameters.Add(code);

        return " AND t.Code IN (" + string.Join(",", Enumerable.Repeat("?", topicCodes.Count)) + ")";
    }

    public async Task<HashSet<int>> GetVerseIdsMatchingTopicsAsync(
        IReadOnlyList<int> verseIds,
        IReadOnlyList<TopicCountConstraint> topics)
    {
        var matched = new HashSet<int>();
        if (verseIds.Count == 0 || topics.Count == 0)
            return matched;

        foreach (var batch in verseIds.Chunk(VerseBatch))
        {
            var parameters = new List<object>();
            var marks = AddMarks(batch, parameters);
            var sql = new StringBuilder();
            sql.Append("SELECT v.Id AS VerseId FROM BibleVerses v WHERE v.Id IN (");
            sql.Append(marks);
            sql.Append(')');
            foreach (var topic in topics)
                TopicAnswerSql.Append(sql, parameters, "v.Id", topic);

            var rows = await QueryAsync<VerseIdOnlyRow>(sql.ToString(), parameters.ToArray());
            foreach (var row in rows)
                matched.Add(row.VerseId);
        }

        return matched;
    }

    public async Task<IReadOnlyList<TopicChapterCountRow>> GetTopicChapterCountsAsync(int topicId, TopicVerseQuery query)
    {
        var parameters = new List<object> { DefaultBookOrderCode, topicId };
        var winnerJoin = TopicWinnerJoin(topicId, query);
        var filter = TopicAnswerFilter(query, parameters);
        return await QueryAsync<TopicChapterCountRow>(
            $"""
            SELECT b.Id AS BookId, b.Code AS BookCode, b.Name AS BookName,
                   v.Chapter AS Chapter, COUNT(DISTINCT v.Id) AS VerseCount
            FROM VerseTopicAnswers a{winnerJoin}
            INNER JOIN BibleVerses v ON v.Id = a.VerseId
            INNER JOIN BibleBooks b ON b.Id = v.BookId
            INNER JOIN BookOrderItems i ON i.BookId = b.Id
            INNER JOIN BookOrders o ON o.Id = i.BookOrderId
            WHERE o.Code = ? AND a.TopicId = ?{filter}
            GROUP BY i."Order", b.Id, b.Code, b.Name, v.Chapter
            ORDER BY i."Order", v.Chapter
            """,
            parameters.ToArray());
    }

    public async Task<IReadOnlyList<TaggedVerseRow>> GetVersesForTopicAsync(
        int topicId,
        TopicVerseQuery query,
        IReadOnlyList<TopicChapterCountRow> chapters)
    {
        if (chapters.Count == 0)
            return [];

        var parameters = new List<object> { DefaultBookOrderCode, topicId };
        var winnerJoin = TopicWinnerJoin(topicId, query);
        var filter = TopicAnswerFilter(query, parameters);
        var chapterSql = AndChapters(chapters, parameters);
        var rows = await QueryAsync<TopicVerseLinkRow>(
            $"""
            SELECT b.Id AS BookId, b.Code AS BookCode, b.Name AS BookName,
                   v.Id AS VerseId, v.Chapter, v.VerseNumber, v.Text,
                   t.Id AS TagId, t.Name AS TagName, t.Subclassifier AS TagSubclassifier
            FROM VerseTopicAnswers a{winnerJoin}
            INNER JOIN BibleVerses v ON v.Id = a.VerseId
            INNER JOIN BibleBooks b ON b.Id = v.BookId
            INNER JOIN BookOrderItems i ON i.BookId = b.Id
            INNER JOIN BookOrders o ON o.Id = i.BookOrderId
            LEFT JOIN VerseTagMappings m ON m.VerseId = v.Id
            LEFT JOIN VerseTags t ON t.Id = m.VerseTagId
            WHERE o.Code = ? AND a.TopicId = ?{filter}{chapterSql}
            ORDER BY i."Order", v.Chapter, v.VerseNumber, m.TagIndex
            """,
            parameters.ToArray());

        var parents = await ParentIdsByChildAsync();
        var verses = new List<TaggedVerseRow>();
        foreach (var group in rows.GroupBy(row => row.VerseId))
        {
            var first = group.First();
            var tags = new List<VerseTagRef>();
            foreach (var row in group)
            {
                if (row.TagId is not int tagId || row.TagName is null)
                    continue;

                tags.Add(new VerseTagRef
                {
                    Id = tagId,
                    Name = row.TagName,
                    Subclassifier = row.TagSubclassifier ?? "",
                });
            }

            verses.Add(new TaggedVerseRow
            {
                VerseId = first.VerseId,
                BookId = first.BookId,
                BookCode = first.BookCode,
                BookName = first.BookName,
                Chapter = first.Chapter,
                VerseNumber = first.VerseNumber,
                Text = first.Text,
                Tags = OrganizeTags(tags, parents),
            });
        }

        return verses;
    }

    public async Task<Dictionary<int, int>> CountMatchingVersesByBookAsync(string sql)
    {
        RequireVerseIdSql(sql);
        var rows = await QueryAsync<BookVerseCountRow>(AnalyzeQuerySql.CountByBook(sql));
        var map = new Dictionary<int, int>(rows.Count);
        foreach (var row in rows)
            map[row.BookId] = row.VerseCount;

        return map;
    }

    public async Task<IReadOnlyList<TopicChapterCountRow>> GetMatchingChapterCountsAsync(string sql)
    {
        RequireVerseIdSql(sql);
        return await QueryAsync<TopicChapterCountRow>(
            AnalyzeQuerySql.ChapterCounts(sql),
            DefaultBookOrderCode);
    }

    public async Task<IReadOnlyList<VersePlaceRow>> GetMatchingVersePlacesAsync(string sql)
    {
        RequireVerseIdSql(sql);
        var rows = await QueryAsync<BookPlaceConcatRow>(AnalyzeQuerySql.VersePlaces(sql));
        var places = new List<VersePlaceRow>();
        foreach (var row in rows)
        {
            if (string.IsNullOrEmpty(row.VerseNumbers))
                continue;

            foreach (var part in row.VerseNumbers.Split(','))
            {
                if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                    continue;

                places.Add(new VersePlaceRow
                {
                    BookId = row.BookId,
                    BookCode = row.BookCode,
                    AccumulatedVerseNumber = number,
                });
            }
        }

        return places;
    }

    public async Task<IReadOnlyList<TaggedVerseRow>> GetMatchingVersesAsync(
        string sql,
        IReadOnlyList<TopicChapterCountRow> chapters)
    {
        RequireVerseIdSql(sql);
        if (chapters.Count == 0)
            return [];

        var pairs = new (int BookId, int Chapter)[chapters.Count];
        for (var index = 0; index < chapters.Count; index++)
            pairs[index] = (chapters[index].BookId, chapters[index].Chapter);

        var rows = await QueryAsync<VerseIdLinkRow>(
            AnalyzeQuerySql.MatchingVerses(sql, pairs),
            DefaultBookOrderCode);
        return await ToTaggedVersesAsync(rows);
    }

    static void RequireVerseIdSql(string sql)
    {
        var rejection = VerseIdSql.Rejection(sql);
        if (rejection is not null)
            throw new InvalidOperationException(rejection);
    }

    public async Task<Dictionary<int, int>> GetVerseCountsByBookAsync()
    {
        var rows = await QueryAsync<BookVerseCountRow>(
            """
            SELECT BookId, COUNT(*) AS VerseCount
            FROM BibleVerses
            GROUP BY BookId
            """);
        return rows.ToDictionary(row => row.BookId, row => row.VerseCount);
    }

    public async Task<Dictionary<int, int>> GetBookIdsByVerseAsync(IReadOnlyList<int> verseIds)
    {
        var map = new Dictionary<int, int>();
        if (verseIds.Count == 0)
            return map;

        foreach (var batch in verseIds.Chunk(VerseBatch))
        {
            var parameters = new List<object>();
            var marks = AddMarks(batch, parameters);
            var rows = await QueryAsync<VerseBookRow>(
                $"SELECT Id AS VerseId, BookId FROM BibleVerses WHERE Id IN ({marks})",
                parameters.ToArray());
            foreach (var row in rows)
                map[row.VerseId] = row.BookId;
        }

        return map;
    }

    public async Task<IReadOnlyList<VersePlaceRow>> GetVersePlacesAsync(IReadOnlyList<int> verseIds)
    {
        if (verseIds.Count == 0)
            return [];

        var rows = new List<VersePlaceRow>();
        foreach (var batch in verseIds.Chunk(VerseBatch))
        {
            var parameters = new List<object>();
            var marks = AddMarks(batch, parameters);
            var part = await QueryAsync<VersePlaceRow>(
                $"""
                SELECT v.Id AS VerseId, v.BookId, b.Code AS BookCode, v.AccumulatedVerseNumber
                FROM BibleVerses v
                INNER JOIN BibleBooks b ON b.Id = v.BookId
                WHERE v.Id IN ({marks})
                """,
                parameters.ToArray());
            rows.AddRange(part);
        }

        return rows;
    }

    public async Task<IReadOnlyList<TaggedVerseRow>> GetVersesByIdsAsync(IReadOnlyList<int> verseIds)
    {
        if (verseIds.Count == 0)
            return [];

        var rows = new List<VerseIdLinkRow>();
        foreach (var batch in verseIds.Chunk(VerseBatch))
        {
            var parameters = new List<object> { DefaultBookOrderCode };
            var marks = AddMarks(batch, parameters);
            var part = await QueryAsync<VerseIdLinkRow>(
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
                WHERE o.Code = ? AND v.Id IN ({marks})
                ORDER BY i."Order", v.Chapter, v.VerseNumber, m.TagIndex
                """,
                parameters.ToArray());
            rows.AddRange(part);
        }

        return await ToTaggedVersesAsync(rows);
    }

    async Task<IReadOnlyList<TaggedVerseRow>> ToTaggedVersesAsync(IReadOnlyList<VerseIdLinkRow> rows)
    {
        if (rows.Count == 0)
            return [];

        var parents = await ParentIdsByChildAsync();
        var verses = new List<TaggedVerseRow>();
        foreach (var group in rows
            .GroupBy(row => row.VerseId)
            .OrderBy(group => group.First().BookOrder)
            .ThenBy(group => group.First().Chapter)
            .ThenBy(group => group.First().VerseNumber))
        {
            var first = group.First();
            var tags = new List<VerseTagRef>();
            foreach (var row in group)
            {
                if (row.TagId is not int tagId || row.TagName is null)
                    continue;

                tags.Add(new VerseTagRef
                {
                    Id = tagId,
                    Name = row.TagName,
                    Subclassifier = row.TagSubclassifier ?? "",
                });
            }

            verses.Add(new TaggedVerseRow
            {
                VerseId = first.VerseId,
                BookId = first.BookId,
                BookCode = first.BookCode,
                BookName = first.BookName,
                Chapter = first.Chapter,
                VerseNumber = first.VerseNumber,
                Text = first.Text,
                Tags = OrganizeTags(tags, parents),
            });
        }

        return verses;
    }

    const int VerseBatch = 300;

    sealed class BookVerseCountRow
    {
        public int BookId { get; set; }
        public int VerseCount { get; set; }
    }

    sealed class BookPlaceConcatRow
    {
        public int BookId { get; set; }
        public string BookCode { get; set; } = "";
        public string VerseNumbers { get; set; } = "";
    }

    sealed class VerseBookRow
    {
        public int VerseId { get; set; }
        public int BookId { get; set; }
    }

    sealed class VerseIdOnlyRow
    {
        public int VerseId { get; set; }
    }

    sealed class VerseIdLinkRow
    {
        public int BookOrder { get; set; }
        public int BookId { get; set; }
        public string BookCode { get; set; } = "";
        public string BookName { get; set; } = "";
        public int VerseId { get; set; }
        public int Chapter { get; set; }
        public int VerseNumber { get; set; }
        public string Text { get; set; } = "";
        public int? TagId { get; set; }
        public string? TagName { get; set; }
        public string? TagSubclassifier { get; set; }
    }

    async Task AttachLabelsAsync(IReadOnlyList<BibleBookRow> books)
    {
        var labels = await QueryAsync<BookLabelRow>(
            $"""
            SELECT m.BookId, l.Name
            FROM BookLabelMappings m
            INNER JOIN BookLabels l ON l.Id = m.BookLabelId
            WHERE l.Name NOT IN ('{BibleBookRow.OldTestament}', '{BibleBookRow.NewTestament}')
            ORDER BY l.Id
            """);

        var labelsByBook = labels
            .GroupBy(label => label.BookId)
            .ToDictionary(group => group.Key, group => group.Select(label => label.Name).ToList());

        foreach (var book in books)
        {
            if (labelsByBook.TryGetValue(book.Id, out var names))
                book.Labels = names;
        }
    }

    sealed class BookLabelRow
    {
        public int BookId { get; set; }
        public string Name { get; set; } = "";
    }

    sealed class VerseTagLinkRow
    {
        public int Chapter { get; set; }
        public int VerseNumber { get; set; }
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Subclassifier { get; set; } = "";
    }

    sealed class TopicVerseLinkRow
    {
        public int BookId { get; set; }
        public string BookCode { get; set; } = "";
        public string BookName { get; set; } = "";
        public int VerseId { get; set; }
        public int Chapter { get; set; }
        public int VerseNumber { get; set; }
        public string Text { get; set; } = "";
        public int? TagId { get; set; }
        public string? TagName { get; set; }
        public string? TagSubclassifier { get; set; }
    }

    async Task AttachVerseTagsAsync(int bookId, int? chapter, IReadOnlyList<BibleVerseRow> verses)
    {
        var links = chapter is int number
            ? await QueryAsync<VerseTagLinkRow>(
                """
                SELECT v.Chapter, v.VerseNumber, t.Id, t.Name, t.Subclassifier
                FROM VerseTagMappings m
                INNER JOIN VerseTags t ON t.Id = m.VerseTagId
                INNER JOIN BibleVerses v ON v.Id = m.VerseId
                WHERE v.BookId = ? AND v.Chapter = ?
                ORDER BY v.VerseNumber, m.TagIndex
                """,
                bookId,
                number)
            : await QueryAsync<VerseTagLinkRow>(
                """
                SELECT v.Chapter, v.VerseNumber, t.Id, t.Name, t.Subclassifier
                FROM VerseTagMappings m
                INNER JOIN VerseTags t ON t.Id = m.VerseTagId
                INNER JOIN BibleVerses v ON v.Id = m.VerseId
                WHERE v.BookId = ?
                ORDER BY v.Chapter, v.VerseNumber, m.TagIndex
                """,
                bookId);

        var parents = await ParentIdsByChildAsync();
        var tagsByVerse = links
            .GroupBy(link => (link.Chapter, link.VerseNumber))
            .ToDictionary(
                group => group.Key,
                group => OrganizeTags(
                    group.Select(link => new VerseTagRef
                    {
                        Id = link.Id,
                        Name = link.Name,
                        Subclassifier = link.Subclassifier,
                    }).ToList(),
                    parents));

        foreach (var verse in verses)
        {
            if (tagsByVerse.TryGetValue((verse.Chapter, verse.VerseNumber), out var tags))
                verse.Tags = tags;
        }
    }

    sealed class ParentLinkRow
    {
        public int TagId { get; set; }
        public int ParentTagId { get; set; }
    }

    async Task<Dictionary<int, List<int>>> ParentIdsByChildAsync()
    {
        var links = await QueryAsync<ParentLinkRow>(
            """
            SELECT link.TagId, link.ParentTagId
            FROM VerseTagParents link
            INNER JOIN VerseTags parent ON parent.Id = link.ParentTagId
            ORDER BY parent.Name
            """);

        var parents = new Dictionary<int, List<int>>();
        foreach (var link in links)
        {
            if (!parents.TryGetValue(link.TagId, out var parentIds))
            {
                parentIds = [];
                parents.Add(link.TagId, parentIds);
            }

            parentIds.Add(link.ParentTagId);
        }

        return parents;
    }

    static List<List<VerseTagRef>> OrganizeTags(
        List<VerseTagRef> tags,
        IReadOnlyDictionary<int, List<int>> parentsByChild)
    {
        var ordered = new List<VerseTagRef>();
        var seen = new HashSet<int>();
        foreach (var tag in tags)
        {
            if (seen.Add(tag.Id))
                ordered.Add(tag);
        }

        var onVerse = ordered.ToDictionary(tag => tag.Id);
        var hasChild = new HashSet<int>();
        foreach (var tag in ordered)
        {
            if (!parentsByChild.TryGetValue(tag.Id, out var parentIds))
                continue;

            foreach (var parentId in parentIds)
            {
                if (onVerse.ContainsKey(parentId))
                    hasChild.Add(parentId);
            }
        }

        var chains = new List<List<VerseTagRef>>();
        foreach (var tag in ordered)
        {
            if (hasChild.Contains(tag.Id))
                continue;

            CollectChains(tag, [], [], onVerse, parentsByChild, chains);
        }

        return chains;
    }

    static void CollectChains(
        VerseTagRef tag,
        List<VerseTagRef> stack,
        HashSet<int> trail,
        Dictionary<int, VerseTagRef> onVerse,
        IReadOnlyDictionary<int, List<int>> parentsByChild,
        List<List<VerseTagRef>> chains)
    {
        if (!trail.Add(tag.Id))
            return;

        stack.Add(tag);
        var parents = new List<VerseTagRef>();
        if (parentsByChild.TryGetValue(tag.Id, out var parentIds))
        {
            foreach (var parentId in parentIds)
            {
                if (onVerse.TryGetValue(parentId, out var parent))
                    parents.Add(parent);
            }
        }

        if (parents.Count == 0)
        {
            var chain = stack.ToList();
            chain.Reverse();
            chains.Add(chain);
        }
        else
        {
            foreach (var parent in parents)
                CollectChains(parent, stack, trail, onVerse, parentsByChild, chains);
        }

        stack.RemoveAt(stack.Count - 1);
        trail.Remove(tag.Id);
    }

    static string AddMarks(IReadOnlyCollection<int> ids, List<object> parameters)
    {
        foreach (var id in ids)
            parameters.Add(id);

        return string.Join(',', Enumerable.Repeat("?", ids.Count));
    }

    static void AppendVerseFilter(StringBuilder sql, List<object> parameters, TagCountFilter filter)
    {
        if (filter.BookIds.Count > 0)
        {
            sql.Append(" AND v.BookId IN (");
            sql.Append(AddMarks(filter.BookIds, parameters));
            sql.Append(')');
        }

        if (filter.TagIds.Count > 0)
        {
            sql.Append(" AND m.VerseId IN (WITH RECURSIVE Descendants AS (");
            if (filter.MatchAnyTag)
                sql.Append(TagSeed(filter.TagIds, parameters));
            else
            {
                parameters.Add(filter.TagIds[0]);
                sql.Append("SELECT ? AS TagId");
            }

            sql.Append(
                """
                 UNION SELECT child.TagId FROM VerseTagParents child INNER JOIN Descendants parent ON parent.TagId = child.ParentTagId) SELECT hit.VerseId FROM VerseTagMappings hit WHERE hit.VerseTagId IN (SELECT TagId FROM Descendants))
                """);

            if (!filter.MatchAnyTag)
            {
                for (var index = 1; index < filter.TagIds.Count; index++)
                {
                    parameters.Add(filter.TagIds[index]);
                    sql.Append(
                        """
                         AND m.VerseId IN (WITH RECURSIVE Descendants AS (SELECT ? AS TagId UNION SELECT child.TagId FROM VerseTagParents child INNER JOIN Descendants parent ON parent.TagId = child.ParentTagId) SELECT hit.VerseId FROM VerseTagMappings hit WHERE hit.VerseTagId IN (SELECT TagId FROM Descendants))
                        """);
                }
            }
        }

        foreach (var topic in filter.Topics)
            TopicAnswerSql.Append(sql, parameters, "m.VerseId", topic);
    }

    async Task AttachOptionsAsync(IReadOnlyList<TopicRow> topics)
    {
        if (topics.Count == 0)
            return;

        var options = await QueryAsync<TopicOptionRow>(
            """
            SELECT Id, TopicId, Text, SortOrder
            FROM TopicOptions
            ORDER BY TopicId, SortOrder, Id
            """);
        var byTopic = new Dictionary<int, List<TopicOptionRow>>();
        foreach (var option in options)
        {
            if (!byTopic.TryGetValue(option.TopicId, out var list))
            {
                list = [];
                byTopic[option.TopicId] = list;
            }

            list.Add(option);
        }

        foreach (var topic in topics)
        {
            if (byTopic.TryGetValue(topic.Id, out var list))
                topic.Options = list;
        }
    }

    static string TopicWinnerJoin(int topicId, TopicVerseQuery query)
    {
        if (!TopicAnswerSql.UsesWinner(query.Kind) || query.OptionId is null)
            return "";

        return "\n" + TopicAnswerSql.WinnerJoin(topicId.ToString(CultureInfo.InvariantCulture));
    }

    static string TopicAnswerFilter(TopicVerseQuery query, List<object> parameters)
    {
        if (query.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            if (query.OptionId is not int optionId)
                return " AND 0";

            parameters.Add(optionId);
            var sql = new StringBuilder(" AND a.OptionId = ?");
            TopicAnswerSql.AppendWinner(sql);
            return sql.ToString();
        }

        parameters.Add(query.Answer);
        parameters.Add(query.Answer);
        parameters.Add(query.Answer);
        return $"""
             AND a.OptionId IS NULL
             AND (
                    (? = 'Yes' AND a.Probability >= {TopicAnswerSql.YesLiteral})
                    OR (? = 'No' AND a.Probability <= {TopicAnswerSql.NoLiteral})
                    OR (? = 'Ambiguous' AND a.Probability > {TopicAnswerSql.NoLiteral} AND a.Probability < {TopicAnswerSql.YesLiteral})
                  )
            """;
    }

    static string ProbabilityRowsSql(string rowFilter, string kindFilter) =>
        $"""
        SELECT a.VerseId, t.Id AS TopicSort, t.Code, t.Title, t.Question, t.Kind,
               a.OptionId, o.SortOrder, o.Text AS OptionText,
               CAST(a.Probability AS REAL) AS Probability
        FROM VerseTopicAnswers a
        INNER JOIN Topics t ON t.Id = a.TopicId
        LEFT JOIN TopicOptions o ON o.Id = a.OptionId
        WHERE 1 = 1{kindFilter}{rowFilter}
        ORDER BY a.VerseId, t.Id, o.SortOrder
        """;

    static List<VerseTopicAnswerRow> AggregateAnswers(IReadOnlyList<TopicProbabilitySqlRow> rows)
    {
        var answers = new List<VerseTopicAnswerRow>();
        foreach (var group in rows.GroupBy(row => (row.VerseId, row.TopicSort)))
        {
            var first = group.First();
            var answer = new VerseTopicAnswerRow
            {
                VerseId = first.VerseId,
                Code = first.Code,
                Title = first.Title,
                Question = first.Question,
                Kind = first.Kind,
            };
            if (first.Kind == TopicKinds.Noul)
            {
                var noul = group.FirstOrDefault(row => row.OptionId is null) ?? first;
                answer.Probability = noul.Probability;
                answer.Answer = TopicMath.NoulLabel(noul.Probability);
                answers.Add(answer);
                continue;
            }

            foreach (var row in group)
            {
                if (row.OptionId is null || row.SortOrder is not int sortOrder)
                    continue;

                answer.Probabilities.Add(new TopicProbabilityShare
                {
                    SortOrder = sortOrder,
                    Text = row.OptionText ?? "",
                    Probability = row.Probability,
                });
            }

            if (answer.Probabilities.Count == 0)
                continue;

            if (first.Kind == TopicKinds.Score)
                answer.Answer = TopicDisplay.Number(TopicMath.ExpectedScore(answer.Probabilities));
            else
            {
                var winner = TopicMath.WinningShare(answer.Probabilities);
                if (winner is null)
                    continue;

                answer.Answer = winner.Text;
                answer.Probability = winner.Probability;
            }

            if (answer.Answer.Length == 0)
                continue;

            answers.Add(answer);
        }

        return answers;
    }

    static VerseTopicChip ChipFrom(VerseTopicAnswerRow row) => new()
    {
        Code = row.Code,
        Title = row.Title,
        Question = row.Question,
        Kind = row.Kind,
        Answer = row.Answer,
        Probability = row.Probability,
    };

    sealed class TopicProbabilitySqlRow
    {
        public int VerseId { get; set; }
        public int TopicSort { get; set; }
        public string Code { get; set; } = "";
        public string Title { get; set; } = "";
        public string Question { get; set; } = "";
        public string Kind { get; set; } = "";
        public int? OptionId { get; set; }
        public int? SortOrder { get; set; }
        public string? OptionText { get; set; }
        public double Probability { get; set; }
    }

    const string TagDescendantsCte =
        """
        WITH RECURSIVE Descendants AS (
            SELECT Id AS TagId FROM VerseTags WHERE Id = ?
            UNION
            SELECT child.TagId
            FROM VerseTagParents child
            INNER JOIN Descendants parent ON parent.TagId = child.ParentTagId
        )
        """;

    static string AndChapters(IReadOnlyList<TopicChapterCountRow> chapters, List<object> parameters)
    {
        var sql = new StringBuilder(" AND (");
        for (var index = 0; index < chapters.Count; index++)
        {
            if (index > 0)
                sql.Append(" OR ");

            parameters.Add(chapters[index].BookId);
            parameters.Add(chapters[index].Chapter);
            sql.Append("(v.BookId = ? AND v.Chapter = ?)");
        }

        sql.Append(')');
        return sql.ToString();
    }

    static string TagSeed(IReadOnlyList<int> tagIds, List<object> parameters)
    {
        var parts = new string[tagIds.Count];
        for (var index = 0; index < tagIds.Count; index++)
        {
            parameters.Add(tagIds[index]);
            parts[index] = index == 0 ? "SELECT ? AS TagId" : "SELECT ?";
        }

        return string.Join(" UNION ", parts);
    }

    public Task<DatabaseManifest?> OpenLocalAsync()
        => RunAsync(async () => await js.InvokeAsync<DatabaseManifest?>("appDb.openLocal"));

    public Task<DatabaseManifest> DownloadAsync<T>(
        string url,
        DatabaseManifest manifest,
        DotNetObjectReference<T> progress) where T : class
        => RunAsync(async () => await js.InvokeAsync<DatabaseManifest>("appDb.download", url, manifest, progress));

    public async Task RemoveAsync()
    {
        await RunAsync(async () =>
        {
            await js.InvokeVoidAsync("appDb.remove");
            return true;
        });
    }

    public async Task<IReadOnlyList<SqlTableResult>> QueryTableAsync(string sql)
    {
        var tables = await RunAsync(async () => await js.InvokeAsync<List<SqlTableResult>>("appDb.queryTable", sql));
        return tables ?? [];
    }

    async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, params object[] parameters)
    {
        var rows = await RunAsync(async () => await js.InvokeAsync<List<T>>("appDb.query", sql, parameters));
        return rows;
    }

    async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        active++;
        try
        {
            if (active == 1)
                QueryingChanged?.Invoke();

            // Paint "Querying..." before the worker runs. A completed gate means it is already showing.
            gate ??= Task.Delay(1);
            await gate;
            return await operation();
        }
        finally
        {
            active--;
            if (active == 0)
            {
                gate = null;
                QueryingChanged?.Invoke();
            }
        }
    }
}
