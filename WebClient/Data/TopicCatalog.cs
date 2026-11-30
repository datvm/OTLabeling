namespace WebClient.Data;

public sealed class TopicCatalog(LabelingDatabase database)
{
    public IReadOnlyList<TopicRow> Topics { get; private set; } = [];

    bool titlesLoaded;

    public async Task LoadTitlesAsync()
    {
        if (titlesLoaded)
            return;

        Topics = (await database.GetTopicsAsync()).ToList();
        titlesLoaded = true;
    }

    public void Reset()
    {
        Topics = [];
        titlesLoaded = false;
    }
}
