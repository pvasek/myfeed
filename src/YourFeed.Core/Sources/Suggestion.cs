namespace YourFeed.Core.Sources;

/// <summary>A channel that may be a person's, waiting for the owner's decision.</summary>
/// <param name="Evidence">Why it may be them, for the owner to judge.</param>
public sealed record Suggestion(string Id, string Handle, ChannelKind Kind, string Address, string Title, string Evidence, bool IsStrong)
{
    public DateTimeOffset? LastPost { get; init; }
    public bool IsMirror { get; init; }

    /// <summary>The channel whose address this would become.</summary>
    public string? Replaces { get; init; }

    /// <summary>A post in the 30 days before it was found.</summary>
    public bool IsActive { get; init; }

    public static string IdFor(string handle, string channelId) => Hash.Of("suggestion", handle.ToLowerInvariant(), channelId);
}

public sealed record SuggestionList(IReadOnlyList<Suggestion> Suggestions)
{
    public static readonly SuggestionList Empty = new([]);
}

/// <summary>Handles waiting to be looked up.</summary>
public sealed record HandleQueue(IReadOnlyList<string> Handles)
{
    public static readonly HandleQueue Empty = new([]);
}
