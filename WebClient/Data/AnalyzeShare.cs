using System.Buffers.Text;
using System.IO.Compression;
using System.Text;

namespace WebClient.Data;

public static class AnalyzeShare
{
    public const string QueryKey = "query";

    const string CompressedPrefix = "g.";

    public static IReadOnlyList<string> Queries(string[]? values)
    {
        if (values is null || values.Length == 0)
            return [];

        var queries = new List<string>(values.Length);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;

            queries.Add(Decode(value));
        }

        return queries;
    }

    public static bool Same(IReadOnlyList<string>? left, IReadOnlyList<string> right)
    {
        var leftCount = left?.Count ?? 0;
        if (leftCount != right.Count)
            return false;

        for (var index = 0; index < right.Count; index++)
        {
            if (!string.Equals(left![index], right[index], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    public static string Path(IReadOnlyList<string> sqls) => Path("analyze", sqls);

    public static string Path(string page, IReadOnlyList<string> sqls)
    {
        if (sqls.Count == 0)
            return page;

        var parts = new string[sqls.Count];
        for (var index = 0; index < sqls.Count; index++)
            parts[index] = QueryKey + "=" + Uri.EscapeDataString(Encode(sqls[index]));

        return page + "?" + string.Join("&", parts);
    }

    static string Encode(string sql)
    {
        var compact = Compact(sql);
        var compressed = CompressedPrefix + Base64Url.EncodeToString(Gzip(Encoding.UTF8.GetBytes(compact)));
        return compressed.Length <= Uri.EscapeDataString(compact).Length
            ? compressed
            : compact;
    }

    static string Decode(string value)
    {
        if (!value.StartsWith(CompressedPrefix, StringComparison.Ordinal))
            return value;

        try
        {
            var bytes = Base64Url.DecodeFromChars(value.AsSpan(CompressedPrefix.Length));
            return Encoding.UTF8.GetString(Gunzip(bytes));
        }
        catch (ArgumentException)
        {
            return value;
        }
        catch (FormatException)
        {
            return value;
        }
        catch (InvalidDataException)
        {
            return value;
        }
    }

    static string Compact(string sql)
    {
        try
        {
            return Minify(sql);
        }
        catch (FormatException)
        {
            return sql.Trim();
        }
    }

    static string Minify(string sql)
    {
        var output = new StringBuilder(sql.Length);
        var lastWasWord = false;
        var index = 0;
        while (index < sql.Length)
        {
            var current = sql[index];
            if (char.IsWhiteSpace(current))
            {
                index++;
                continue;
            }

            if (current == '-' && index + 1 < sql.Length && sql[index + 1] == '-')
            {
                index += 2;
                while (index < sql.Length && sql[index] != '\n')
                    index++;
                continue;
            }

            if (current == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
            {
                index = SkipBlockComment(sql, index);
                continue;
            }

            if (current is '\'' or '"' or '`')
            {
                var start = index;
                index = SkipQuote(sql, index, current);
                AppendToken(output, sql, start, index, ref lastWasWord, word: true);
                continue;
            }

            if (current == '[')
            {
                var start = index;
                index = SkipBracket(sql, index);
                AppendToken(output, sql, start, index, ref lastWasWord, word: true);
                continue;
            }

            if (IsIdentStart(current))
            {
                var start = index;
                index++;
                while (index < sql.Length && IsIdent(sql[index]))
                    index++;
                AppendToken(output, sql, start, index, ref lastWasWord, word: true);
                continue;
            }

            if (char.IsAsciiDigit(current))
            {
                var start = index;
                index = SkipNumber(sql, index);
                AppendToken(output, sql, start, index, ref lastWasWord, word: true);
                continue;
            }

            output.Append(current);
            lastWasWord = false;
            index++;
        }

        return output.ToString();
    }

    static void AppendToken(
        StringBuilder output,
        string sql,
        int start,
        int end,
        ref bool lastWasWord,
        bool word)
    {
        if (word && lastWasWord)
            output.Append(' ');

        output.Append(sql, start, end - start);
        lastWasWord = word;
    }

    static int SkipNumber(string sql, int index)
    {
        index++;
        while (index < sql.Length && char.IsAsciiDigit(sql[index]))
            index++;

        if (index < sql.Length && sql[index] == '.'
            && index + 1 < sql.Length && char.IsAsciiDigit(sql[index + 1]))
        {
            index += 2;
            while (index < sql.Length && char.IsAsciiDigit(sql[index]))
                index++;
        }

        if (index < sql.Length && sql[index] is 'e' or 'E')
        {
            var next = index + 1;
            if (next < sql.Length && sql[next] is '+' or '-')
                next++;
            if (next < sql.Length && char.IsAsciiDigit(sql[next]))
            {
                index = next + 1;
                while (index < sql.Length && char.IsAsciiDigit(sql[index]))
                    index++;
            }
        }

        return index;
    }

    static int SkipBlockComment(string text, int index)
    {
        index += 2;
        while (index < text.Length)
        {
            if (text[index] == '*' && index + 1 < text.Length && text[index + 1] == '/')
                return index + 2;

            index++;
        }

        throw new FormatException();
    }

    static int SkipQuote(string text, int index, char quote)
    {
        index++;
        while (index < text.Length)
        {
            if (text[index] == quote)
            {
                if (index + 1 < text.Length && text[index + 1] == quote)
                {
                    index += 2;
                    continue;
                }

                return index + 1;
            }

            index++;
        }

        throw new FormatException();
    }

    static int SkipBracket(string text, int index)
    {
        index++;
        while (index < text.Length)
        {
            if (text[index] == ']')
            {
                if (index + 1 < text.Length && text[index + 1] == ']')
                {
                    index += 2;
                    continue;
                }

                return index + 1;
            }

            index++;
        }

        throw new FormatException();
    }

    static bool IsIdentStart(char value) => char.IsAsciiLetter(value) || value == '_';

    static bool IsIdent(char value) => IsIdentStart(value) || char.IsAsciiDigit(value);

    static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            gzip.Write(data, 0, data.Length);

        return output.ToArray();
    }

    static byte[] Gunzip(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }
}
