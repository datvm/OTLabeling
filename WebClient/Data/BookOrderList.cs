namespace WebClient.Data;

public static class BookOrderList
{
    public static List<BibleBookRow> WithEnglishNtFallback(
        IReadOnlyList<BibleBookRow> chosen,
        IReadOnlyList<BibleBookRow> english)
    {
        var next = new List<BibleBookRow>(chosen.Count + english.Count);
        var seen = new HashSet<int>();
        var hasNt = false;
        foreach (var book in chosen)
        {
            if (!seen.Add(book.Id))
                continue;

            next.Add(book);
            if (book.Testament == BibleBookRow.NewTestament)
                hasNt = true;
        }

        if (hasNt)
            return next;

        foreach (var book in english)
        {
            if (book.Testament != BibleBookRow.NewTestament || !seen.Add(book.Id))
                continue;

            next.Add(book);
        }

        return next;
    }
}
