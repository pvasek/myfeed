namespace YourFeed.Core;

/// <summary>What everyone can change for themselves.</summary>
public sealed record Settings
{
    /// <summary>The setup for new people was finished or skipped.</summary>
    public bool IsSetUp { get; init; }

    public NitterSettings Nitter { get; init; } = new(false, ["nitter.netbub.com", "nitter.mie.foundation", "nitter.kareem.one", "nitter.mizuki.st"]);

    public XSettings X { get; init; } = new([], 20, 10);

    /// <summary>The most Claude may cost in a month, in dollars.</summary>
    public decimal MonthlyLimit { get; init; } = 20;

    /// <summary>The model of each step that isn't done by its usual one.</summary>
    public IReadOnlyDictionary<string, string> Models { get; init; } = new Dictionary<string, string>();
}

/// <summary>Reading X through public Nitter instances. Off unless the owner switches it on.</summary>
public sealed record NitterSettings(bool On, IReadOnlyList<string> Instances);

/// <summary>People read through X's own API, which costs money for every post.</summary>
/// <param name="MonthlyLimit">Dollars.</param>
/// <param name="PerDay">The most posts of one person a day (UTC), the newest first.</param>
public sealed record XSettings(IReadOnlyList<string> Handles, decimal MonthlyLimit, int PerDay);

/// <summary>Instances that failed, and until when they are left alone.</summary>
public sealed record NitterState(IReadOnlyDictionary<string, DateTimeOffset> SkipUntil)
{
    public static readonly NitterState Empty = new(new Dictionary<string, DateTimeOffset>());
}
