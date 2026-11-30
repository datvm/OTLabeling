namespace VerseLabeling.Services;

static class TopicCheck
{
    public const decimal YesAt = 0.7m;
    public const decimal NoAt = 0.3m;

    static readonly JsonSerializerOptions ResponseOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static (long? Input, long? Output) ReadUsage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return (null, null);

            if (!document.RootElement.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return (null, null);

            long? input = usage.TryGetProperty("input_tokens", out var inputValue) && inputValue.TryGetInt64(out var inputTokens)
                ? inputTokens
                : null;
            long? output = usage.TryGetProperty("output_tokens", out var outputValue) && outputValue.TryGetInt64(out var outputTokens)
                ? outputTokens
                : null;
            return (input, output);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    public static JevResponse Parse(string body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new LabelingException("The body is not one JSON object.");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new LabelingException("The body is not one JSON object.");

            try
            {
                return document.RootElement.Deserialize<JevResponse>(ResponseOptions)
                    ?? throw new LabelingException("The body is not one JSON object.");
            }
            catch (JsonException)
            {
                throw new LabelingException("A JSON value has the wrong type.");
            }
        }
    }

    public static TopicChecked Check(
        JevResponse response,
        IReadOnlyList<BibleVerse> verses,
        IReadOnlyList<RunTopic> topics)
    {
        var answers = response.Answers ?? throw new LabelingException("A JSON value has the wrong type.");
        var expected = new Dictionary<string, (BibleVerse Verse, RunTopic Topic)>(StringComparer.Ordinal);
        foreach (var verse in verses)
        {
            foreach (var topic in topics)
                expected[TopicPrompt.Key(verse.VerseNumber, topic.SortOrder)] = (verse, topic);
        }

        var errors = new List<string>();
        foreach (var key in answers.Keys)
        {
            if (!expected.ContainsKey(key))
                errors.Add($"Answer '{key}' is not a question from this request.");
        }

        var verdicts = new List<TopicVerdict>();
        foreach (var pair in expected)
        {
            var verseNumber = pair.Value.Verse.VerseNumber;
            var code = pair.Value.Topic.Code;
            if (!answers.TryGetValue(pair.Key, out var answer))
            {
                errors.Add($"Verse {verseNumber} topic {code} is absent.");
                continue;
            }

            if (!ReadVerdict(answer, pair.Value.Topic, verseNumber, errors, out var verdict))
                continue;

            verdicts.Add(verdict);
        }

        if (errors.Count > 0)
            verdicts.Clear();

        return new TopicChecked(errors, verdicts);
    }

    public const string Yes = "Yes";
    public const string No = "No";
    public const string Ambiguous = "Ambiguous";

    public static string Decide(decimal probability)
    {
        if (probability >= YesAt)
            return Yes;

        if (probability <= NoAt)
            return No;

        return Ambiguous;
    }

    static bool ReadVerdict(
        JevAnswer answer,
        RunTopic topic,
        int verseNumber,
        List<string> errors,
        out TopicVerdict verdict)
    {
        verdict = null!;
        var code = topic.Code;
        if (topic.Kind == TopicKind.Score)
        {
            if (!string.Equals(answer.Type, "score", StringComparison.Ordinal))
            {
                errors.Add($"Verse {verseNumber} topic {code} is not a score.");
                return false;
            }

            var probabilities = ReadIndexedProbabilities(answer.Probabilities, topic.Levels, verseNumber, code, "level", "levels", errors);
            if (probabilities is null)
                return false;

            verdict = new TopicVerdict(verseNumber, topic, ExpectedText(probabilities), null, probabilities);
            return true;
        }

        if (topic.Kind == TopicKind.Choice)
        {
            if (!string.Equals(answer.Type, "choice", StringComparison.Ordinal))
            {
                errors.Add($"Verse {verseNumber} topic {code} is not a category.");
                return false;
            }

            var probabilities = ReadIndexedProbabilities(answer.Probabilities, topic.Categories, verseNumber, code, "option", "options", errors);
            if (probabilities is null)
                return false;

            if (probabilities.Count == 0)
            {
                errors.Add($"Verse {verseNumber} topic {code} has no probabilities.");
                return false;
            }

            verdict = new TopicVerdict(verseNumber, topic, Winning(probabilities).Text, null, probabilities);
            return true;
        }

        if (!string.Equals(answer.Type, "noul", StringComparison.Ordinal) || answer.Noul is not decimal probability)
        {
            errors.Add($"Verse {verseNumber} topic {code} is not a yes/no answer.");
            return false;
        }

        if (probability < 0 || probability > 1)
        {
            errors.Add($"Verse {verseNumber} topic {code} has a probability outside 0 to 1.");
            return false;
        }

        verdict = new TopicVerdict(verseNumber, topic, Decide(probability), probability, []);
        return true;
    }

    static List<TopicProbability>? ReadIndexedProbabilities(
        Dictionary<string, decimal>? source,
        IReadOnlyList<string> options,
        int verseNumber,
        string code,
        string singular,
        string plural,
        List<string> errors)
    {
        if (source is null)
        {
            errors.Add($"Verse {verseNumber} topic {code} has no probabilities.");
            return null;
        }

        if (source.Count != options.Count)
        {
            errors.Add($"Verse {verseNumber} topic {code} has {source.Count} probabilities for {options.Count} {plural}.");
            return null;
        }

        var rows = new List<TopicProbability>(options.Count);
        for (var index = 0; index < options.Count; index++)
        {
            var key = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!source.TryGetValue(key, out var probability))
            {
                errors.Add($"Verse {verseNumber} topic {code} has no probability for {singular} {key}.");
                return null;
            }

            if (probability < 0 || probability > 1)
            {
                errors.Add($"Verse {verseNumber} topic {code} has a probability outside 0 to 1.");
                return null;
            }

            rows.Add(new TopicProbability(index, options[index], probability));
        }

        return rows;
    }

    static string ExpectedText(IReadOnlyList<TopicProbability> rows)
    {
        decimal sum = 0;
        foreach (var row in rows)
            sum += row.SortOrder * row.Probability;

        return sum.ToString("0.################", System.Globalization.CultureInfo.InvariantCulture);
    }

    // Highest Probability. Equal probabilities keep the earlier option (lowest SortOrder).
    internal static TopicProbability Winning(IReadOnlyList<TopicProbability> rows)
    {
        var winner = rows[0];
        for (var index = 1; index < rows.Count; index++)
        {
            if (rows[index].Probability > winner.Probability)
                winner = rows[index];
        }

        return winner;
    }
}

sealed class JevResponse
{
    public Dictionary<string, JevAnswer>? Answers { get; set; }
}

sealed class JevAnswer
{
    public string? Type { get; set; }
    public decimal? Noul { get; set; }
    public Dictionary<string, decimal>? Probabilities { get; set; }
}

sealed record TopicChecked(IReadOnlyList<string> Errors, IReadOnlyList<TopicVerdict> Verdicts);

sealed record TopicProbability(int SortOrder, string Text, decimal Probability);

sealed record TopicVerdict(
    int VerseNumber,
    RunTopic Topic,
    string Answer,
    decimal? Probability,
    IReadOnlyList<TopicProbability> Probabilities);
