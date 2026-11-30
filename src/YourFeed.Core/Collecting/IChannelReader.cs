namespace YourFeed.Core.Collecting;

/// <summary>Reads one kind of channel.</summary>
public interface IChannelReader
{
    ChannelKind Kind { get; }

    /// <summary>The least time between two fetches of a channel, when it is more than the time between runs.</summary>
    TimeSpan? Interval => null;

    /// <summary>What the channel lists now. The collector decides what of it is new.</summary>
    Task<FetchResult> FetchAsync(Channel channel, FetchCursor since, CancellationToken ct = default);
}

/// <summary>Where the last fetch of a channel stopped.</summary>
public sealed record FetchCursor(string? ETag = null, string? LastModified = null);

public sealed record FetchResult(IReadOnlyList<Entry> Entries, FetchCursor Next, bool Unchanged = false)
{
    public Uri? MovedTo { get; init; }
}

/// <summary>One entry as listed by a channel.</summary>
public sealed record Entry(string SourceId, string Title, string? Link, string Excerpt, DateTimeOffset? Published)
{
    public string? Image { get; init; }

    public bool IsPost { get; init; }
    public string? PostLink { get; init; }

    /// <summary>The content as the channel sent it. Only looked at for digests, and never stored or shown.</summary>
    public string? Html { get; init; }

    /// <summary>The whole text, when the channel carries it.</summary>
    public string? FullText { get; init; }
}
