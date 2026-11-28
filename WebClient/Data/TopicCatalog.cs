namespace WebClient.Data;

public sealed class TopicCatalog(LabelingDatabase database)
{
    public IReadOnlyList<TopicRow> Topics { get; private set; } = [];
    public bool Loaded { get; private set; }

    readonly Dictionary<int, List<VerseTopicChip>> chipsByVerse = [];
    readonly Dictionary<string, Dictionary<string, HashSet<int>>> versesByCode = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Dictionary<string, Dictionary<int, double>>> optionProbabilityByCode = new(StringComparer.OrdinalIgnoreCase);
    bool titlesLoaded;

    public async Task LoadAsync()
    {
        if (Loaded)
            return;

        if (!titlesLoaded)
            Topics = (await database.GetTopicsAsync()).ToList();

        foreach (var answer in await database.GetVerseTopicAnswersAsync())
        {
            if (answer.Kind is TopicKinds.Score or TopicKinds.Choice)
            {
                AddProbabilities(answer);
                AddChip(answer);
                continue;
            }

            if (answer.Kind != TopicKinds.Noul)
                continue;

            AddAnswer(answer);
            if (answer.Answer is not ("Yes" or "Ambiguous"))
                continue;

            AddChip(answer);
        }

        Loaded = true;
        titlesLoaded = true;
    }

    public async Task LoadTitlesAsync()
    {
        if (Loaded || titlesLoaded)
            return;

        Topics = (await database.GetTopicsAsync()).ToList();
        titlesLoaded = true;
    }

    public void Reset()
    {
        Topics = [];
        chipsByVerse.Clear();
        versesByCode.Clear();
        optionProbabilityByCode.Clear();
        Loaded = false;
        titlesLoaded = false;
    }

    public IReadOnlyList<VerseTopicChip> ChipsFor(int verseId) =>
        chipsByVerse.TryGetValue(verseId, out var chips) ? chips : [];

    public bool Matches(int verseId, IReadOnlyDictionary<string, string> constraints)
    {
        foreach (var (code, answer) in constraints)
        {
            if (!VerseMatches(code, answer, verseId))
                return false;
        }

        return true;
    }

    public HashSet<int>? MatchingVerseIds(IReadOnlyDictionary<string, string> constraints)
    {
        if (constraints.Count == 0)
            return null;

        HashSet<int>? matched = null;
        foreach (var (code, answer) in constraints)
        {
            var verses = VersesFor(code, answer);
            if (matched is null)
                matched = verses;
            else
                matched.IntersectWith(verses);
        }

        return matched;
    }

    void AddAnswer(VerseTopicAnswerRow answer)
    {
        if (!versesByCode.TryGetValue(answer.Code, out var byAnswer))
        {
            byAnswer = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            versesByCode[answer.Code] = byAnswer;
        }

        if (!byAnswer.TryGetValue(answer.Answer, out var verses))
        {
            verses = [];
            byAnswer[answer.Answer] = verses;
        }

        verses.Add(answer.VerseId);
    }

    void AddProbabilities(VerseTopicAnswerRow answer)
    {
        if (!optionProbabilityByCode.TryGetValue(answer.Code, out var byOption))
        {
            byOption = new Dictionary<string, Dictionary<int, double>>(StringComparer.OrdinalIgnoreCase);
            optionProbabilityByCode[answer.Code] = byOption;
        }

        foreach (var item in answer.Probabilities)
        {
            if (!byOption.TryGetValue(item.Text, out var verses))
            {
                verses = [];
                byOption[item.Text] = verses;
            }

            verses[answer.VerseId] = item.Probability;
        }
    }

    void AddChip(VerseTopicAnswerRow answer)
    {
        if (!chipsByVerse.TryGetValue(answer.VerseId, out var chips))
        {
            chips = [];
            chipsByVerse[answer.VerseId] = chips;
        }

        chips.Add(new VerseTopicChip
        {
            Code = answer.Code,
            Title = answer.Title,
            Question = answer.Question,
            Kind = answer.Kind,
            Answer = answer.Answer,
            Probability = answer.Probability,
        });
    }

    bool VerseMatches(string code, string answer, int verseId)
    {
        var topic = TopicByCode(code);
        if (topic is null)
            return false;

        if (topic.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            if (!TopicOptionFilter.TryParse(answer, topic, out var option, out var min, out var max) || option is null)
                return false;

            return optionProbabilityByCode.TryGetValue(topic.Code, out var byOption)
                && byOption.TryGetValue(option.Text, out var verses)
                && verses.TryGetValue(verseId, out var probability)
                && TopicOptionFilter.Matches(min, max, probability);
        }

        return versesByCode.TryGetValue(topic.Code, out var byAnswer)
            && byAnswer.TryGetValue(answer, out var noulVerses)
            && noulVerses.Contains(verseId);
    }

    HashSet<int> VersesFor(string code, string answer)
    {
        var topic = TopicByCode(code);
        if (topic is null)
            return [];

        if (topic.Kind is TopicKinds.Score or TopicKinds.Choice)
        {
            var matched = new HashSet<int>();
            if (!TopicOptionFilter.TryParse(answer, topic, out var option, out var min, out var max) || option is null)
                return matched;

            if (!optionProbabilityByCode.TryGetValue(topic.Code, out var byOption)
                || !byOption.TryGetValue(option.Text, out var verses))
                return matched;

            foreach (var (verseId, probability) in verses)
            {
                if (TopicOptionFilter.Matches(min, max, probability))
                    matched.Add(verseId);
            }

            return matched;
        }

        if (versesByCode.TryGetValue(topic.Code, out var byAnswer) && byAnswer.TryGetValue(answer, out var noulVerses))
            return new HashSet<int>(noulVerses);

        return [];
    }

    TopicRow? TopicByCode(string code)
    {
        foreach (var topic in Topics)
        {
            if (topic.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                return topic;
        }

        return null;
    }
}
