namespace YourFeed.Core;

/// <summary>How reading a channel has been going, and where the next fetch starts.</summary>
public sealed record ChannelHealth
{
    public string? ETag { get; init; }
    public string? LastModified { get; init; }

    /// <summary>The channel is left alone until then.</summary>
    public DateTimeOffset? NotBefore { get; init; }

    public DateTimeOffset? LastAttempt { get; init; }
    public DateTimeOffset? LastSuccess { get; init; }
    public DateTimeOffset? LastNewItem { get; init; }

    /// <summary>The newest date the channel has ever listed.</summary>
    public DateTimeOffset? NewestEntry { get; init; }

    /// <summary>The usual number of days between two entries.</summary>
    public int? UsualDays { get; init; }

    /// <summary>Where the channel says it has moved for good.</summary>
    public string? MovedTo { get; init; }

    /// <summary>Failures in a row, and the latest reason in plain words.</summary>
    public int Failures { get; init; }
    public string? LastError { get; init; }
}

public sealed record HealthList(IReadOnlyDictionary<string, ChannelHealth> Channels)
{
    public static readonly HealthList Empty = new(new Dictionary<string, ChannelHealth>());

    public ChannelHealth Of(string channelId) => Channels.GetValueOrDefault(channelId) ?? new ChannelHealth();
}
