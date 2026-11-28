namespace WebClient.Data;

public sealed class TagCountFilter
{
    public IReadOnlyList<int> BookIds { get; init; } = [];
    public IReadOnlyList<int> TagIds { get; init; } = [];
    public bool MatchAnyTag { get; init; }
    public IReadOnlyList<TopicCountConstraint> Topics { get; init; } = [];
}

public sealed class TopicCountConstraint
{
    public required string Code { get; init; }
    public string Kind { get; init; } = TopicKinds.Noul;
    public required string Answer { get; init; }
    public int? OptionId { get; init; }
    public double? MinProbability { get; init; }
    public double? MaxProbability { get; init; }
}
