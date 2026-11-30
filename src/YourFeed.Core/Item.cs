using YourFeed.Storage;

namespace YourFeed.Core;

/// <summary>One post or article from a channel.</summary>
public sealed record Item(
    string Id, string ChannelId, string Title, string? Link, string Excerpt, DateTimeOffset Published, DateTimeOffset Collected)
    : ILogRecord
{
    /// <summary>Where the source says a picture is. Not trusted, and never shown directly.</summary>
    public string? Image { get; init; }

    /// <summary>A short post by a person, rather than an article.</summary>
    public bool IsPost { get; init; }

    /// <summary>The post itself, when the link leads to what the post is about.</summary>
    public string? PostLink { get; init; }
}
