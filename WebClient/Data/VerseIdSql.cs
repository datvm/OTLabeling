namespace WebClient.Data;

public static class VerseIdSql
{
    public static readonly string Note =
        $"""
        Intention
        Return one SQLite SELECT, or one WITH that ends in SELECT. The result must include a VerseId column of matching BibleVerses.Id values. Run one statement.

        Schema
        Topics.Kind is Noul, Score, or Choice.
        Topics holds the question: Code, Title, Kind, Question, and Note. Note may be empty.
        TopicOptions holds Score levels and Choice options. Noul topics have no TopicOptions rows.
        Score SortOrder is the 0-based level index.
        VerseTopicAnswers holds the probabilities. One row is one probability.
        Probability is text for a number from 0 to 1, such as 0.9.
        OptionId is null for a Noul answer. A verse has one Noul row per topic.
        OptionId is a TopicOptions id for a Score or Choice answer. A verse has one row per option per topic. Choice and Score store the full vector in VerseTopicAnswers.
        Yes is a Noul Probability >= {TopicAnswerSql.YesLiteral}.
        No is a Noul Probability <= {TopicAnswerSql.NoLiteral}.
        Ambiguous is a Noul Probability > {TopicAnswerSql.NoLiteral} and Probability < {TopicAnswerSql.YesLiteral}.
        A Score display value is the sum of SortOrder times Probability for that verse and topic. It is not a column.
        A winning Choice or Score option is the TopicOptions row with the highest Probability for that verse and topic. Equal probabilities can match more than one option. It is not a column.
        Look up Topics.Id from Code. Look up TopicOptions.Id from Text.

        A tag includes its descendants. VerseTagParents.TagId is the child and ParentTagId is the parent.
        Quote BookOrderItems."Order". The English book order code is ENG.

        BibleBooks: Id, Code, Name
        BibleVerses: Id, BookId, Chapter, VerseNumber, Text, AccumulatedVerseNumber
        BookLabels: Id, Name
        BookLabelMappings: Id, BookId, BookLabelId
        BookOrders: Id, Code, Name
        BookOrderItems: Id, BookOrderId, BookId, Order
        ChapterContexts: Id, BookId, Chapter, SummarySoFar, ImmediateContext
        Topics: Id, Code, Title, Question, Kind, Note
        TopicOptions: Id, TopicId, SortOrder, Text
        VerseTags: Id, Name, Subclassifier
        VerseTagMappings: Id, VerseId, VerseTagId, TagIndex
        VerseTagParents: Id, TagId, ParentTagId
        VerseTopicAnswers: Id, VerseId, TopicId, OptionId, Probability

        Examples
        Wrap a topic filter as v.Id IN (SELECT a.VerseId ...). Key Choice and Score winners with a grouped MAX join on TopicId.

        HasFearNot (Noul), Yes:

        SELECT v.Id AS VerseId
        FROM BibleVerses v
        WHERE v.Id IN (
                    SELECT a.VerseId
                    FROM VerseTopicAnswers a
                    WHERE a.TopicId = 12
                      AND {TopicAnswerSql.NoulPredicate("Yes")}
                )

        LiteraryForm (Choice), winning option Poetry / wisdom:

        SELECT v.Id AS VerseId
        FROM BibleVerses v
        WHERE v.Id IN (
                    SELECT a.VerseId
                    FROM VerseTopicAnswers a
                    INNER JOIN (
                      SELECT VerseId, MAX(CAST(Probability AS REAL)) AS MaxP
                      FROM VerseTopicAnswers
                      WHERE TopicId = 11
                      GROUP BY VerseId
                    ) w ON w.VerseId = a.VerseId
                    WHERE a.TopicId = 11 AND a.OptionId = 32
                      AND CAST(a.Probability AS REAL) = w.MaxP
                )

        MessianicIntensity (Score), winning option Strong and prominent:

        SELECT v.Id AS VerseId
        FROM BibleVerses v
        WHERE v.Id IN (
                    SELECT a.VerseId
                    FROM VerseTopicAnswers a
                    INNER JOIN (
                      SELECT VerseId, MAX(CAST(Probability AS REAL)) AS MaxP
                      FROM VerseTopicAnswers
                      WHERE TopicId = 5
                      GROUP BY VerseId
                    ) w ON w.VerseId = a.VerseId
                    WHERE a.TopicId = 5 AND a.OptionId = 4
                      AND CAST(a.Probability AS REAL) = w.MaxP
                )
        """;

    public static string? Rejection(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return "Enter one SELECT or WITH statement.";

        List<string> statements;
        try
        {
            statements = SplitStatements(source);
        }
        catch (FormatException)
        {
            return "Close the quote, comment, or parenthesis.";
        }

        if (statements.Count == 0)
            return "Enter one SELECT or WITH statement.";

        if (statements.Count != 1)
            return "Run one statement.";

        var keyword = FirstKeyword(statements[0]);
        if (keyword is null)
            return "Enter one SELECT or WITH statement.";

        if (keyword.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
            return null;

        if (!keyword.Equals("WITH", StringComparison.OrdinalIgnoreCase))
            return "Run a SELECT or WITH statement.";

        try
        {
            return WithEndsInSelect(statements[0])
                ? null
                : "A WITH statement must end in SELECT.";
        }
        catch (FormatException)
        {
            return "Close the quote, comment, or parenthesis.";
        }
    }

    static List<string> SplitStatements(string text)
    {
        var statements = new List<string>();
        var start = 0;
        var index = 0;
        var meaningful = false;
        while (index < text.Length)
        {
            var current = text[index];
            if (current == '-' && index + 1 < text.Length && text[index + 1] == '-')
            {
                index += 2;
                while (index < text.Length && text[index] != '\n')
                    index++;
                continue;
            }

            if (current == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                index = SkipBlockComment(text, index);
                continue;
            }

            if (current == '\'')
            {
                meaningful = true;
                index = SkipQuote(text, index, '\'');
                continue;
            }

            if (current == '"')
            {
                meaningful = true;
                index = SkipQuote(text, index, '"');
                continue;
            }

            if (current == '[')
            {
                meaningful = true;
                index = SkipBracket(text, index);
                continue;
            }

            if (current == ';')
            {
                if (meaningful)
                    statements.Add(text[start..index]);

                index++;
                start = index;
                meaningful = false;
                continue;
            }

            if (!char.IsWhiteSpace(current))
                meaningful = true;

            index++;
        }

        if (meaningful)
            statements.Add(text[start..]);

        return statements;
    }

    static bool WithEndsInSelect(string statement)
    {
        var index = SkipTrivia(statement, 0);
        if (!TryConsumeKeyword(statement, ref index, "WITH"))
            return false;

        index = SkipTrivia(statement, index);
        TryConsumeKeyword(statement, ref index, "RECURSIVE");
        while (true)
        {
            index = SkipTrivia(statement, index);
            if (!TryConsumeIdent(statement, ref index))
                return false;

            index = SkipTrivia(statement, index);
            if (index < statement.Length && statement[index] == '(')
            {
                if (!TrySkipParens(statement, ref index))
                    return false;

                index = SkipTrivia(statement, index);
            }

            if (!TryConsumeKeyword(statement, ref index, "AS"))
                return false;

            index = SkipTrivia(statement, index);
            if (TryConsumeKeyword(statement, ref index, "NOT"))
            {
                index = SkipTrivia(statement, index);
                if (!TryConsumeKeyword(statement, ref index, "MATERIALIZED"))
                    return false;

                index = SkipTrivia(statement, index);
            }
            else if (TryConsumeKeyword(statement, ref index, "MATERIALIZED"))
            {
                index = SkipTrivia(statement, index);
            }

            if (index >= statement.Length || statement[index] != '(' || !TrySkipParens(statement, ref index))
                return false;

            index = SkipTrivia(statement, index);
            if (index < statement.Length && statement[index] == ',')
            {
                index++;
                continue;
            }

            break;
        }

        index = SkipTrivia(statement, index);
        return TryConsumeKeyword(statement, ref index, "SELECT");
    }

    static string? FirstKeyword(string statement)
    {
        var index = SkipTrivia(statement, 0);
        if (index >= statement.Length || !IsIdentStart(statement[index]))
            return null;

        var start = index;
        while (index < statement.Length && IsIdent(statement[index]))
            index++;

        return statement[start..index];
    }

    static int SkipTrivia(string text, int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }

            if (text[index] == '-' && index + 1 < text.Length && text[index + 1] == '-')
            {
                index += 2;
                while (index < text.Length && text[index] != '\n')
                    index++;
                continue;
            }

            if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                index = SkipBlockComment(text, index);
                continue;
            }

            break;
        }

        return index;
    }

    static bool TrySkipParens(string text, ref int index)
    {
        if (index >= text.Length || text[index] != '(')
            return false;

        var depth = 0;
        while (index < text.Length)
        {
            var current = text[index];
            if (current == '-' && index + 1 < text.Length && text[index + 1] == '-')
            {
                index += 2;
                while (index < text.Length && text[index] != '\n')
                    index++;
                continue;
            }

            if (current == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                index = SkipBlockComment(text, index);
                continue;
            }

            if (current == '\'')
            {
                index = SkipQuote(text, index, '\'');
                continue;
            }

            if (current == '"')
            {
                index = SkipQuote(text, index, '"');
                continue;
            }

            if (current == '[')
            {
                index = SkipBracket(text, index);
                continue;
            }

            if (current == '(')
            {
                depth++;
                index++;
                continue;
            }

            if (current == ')')
            {
                depth--;
                index++;
                if (depth == 0)
                    return true;

                continue;
            }

            index++;
        }

        return false;
    }

    static bool TryConsumeKeyword(string text, ref int index, string keyword)
    {
        if (index >= text.Length || !IsIdentStart(text[index]))
            return false;

        var start = index;
        var end = index;
        while (end < text.Length && IsIdent(text[end]))
            end++;

        if (!text.AsSpan(start, end - start).Equals(keyword, StringComparison.OrdinalIgnoreCase))
            return false;

        index = end;
        return true;
    }

    static bool TryConsumeIdent(string text, ref int index)
    {
        if (index >= text.Length)
            return false;

        if (text[index] == '"')
        {
            index = SkipQuote(text, index, '"');
            return true;
        }

        if (text[index] == '[')
        {
            index = SkipBracket(text, index);
            return true;
        }

        if (!IsIdentStart(text[index]))
            return false;

        while (index < text.Length && IsIdent(text[index]))
            index++;

        return true;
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
}
