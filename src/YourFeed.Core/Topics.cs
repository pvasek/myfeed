namespace YourFeed.Core;

public sealed record Topic(string Id, string Name)
{
    public Tuning.Weight Weight { get; init; }
}

public sealed record TopicList(IReadOnlyList<Topic> Topics)
{
    public static readonly TopicList Empty = new([]);
}
