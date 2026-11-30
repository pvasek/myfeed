namespace YourFeed.Core;

/// <summary>What the owner can change.</summary>
public sealed record Settings
{
    public NitterSettings Nitter { get; init; } = new(false, ["nitter.netbub.com", "nitter.mie.foundation", "nitter.kareem.one", "nitter.mizuki.st"]);

    /// <summary>The most Claude may cost in a month, in dollars.</summary>
    public decimal MonthlyLimit { get; init; } = 20;

    /// <summary>The model of each step that isn't done by its usual one.</summary>
    public IReadOnlyDictionary<string, string> Models { get; init; } = new Dictionary<string, string>();
}

/// <summary>Reading X through public Nitter instances. Off unless the owner switches it on.</summary>
public sealed record NitterSettings(bool On, IReadOnlyList<string> Instances);

/// <summary>Instances that failed, and until when they are left alone.</summary>
public sealed record NitterState(IReadOnlyDictionary<string, DateTimeOffset> SkipUntil)
{
    public static readonly NitterState Empty = new(new Dictionary<string, DateTimeOffset>());
}
