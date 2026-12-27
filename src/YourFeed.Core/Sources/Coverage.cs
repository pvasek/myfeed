namespace YourFeed.Core.Sources;

public static class Coverage
{
    /// <summary>Read, and with a post in the last 30 days as far as is known.</summary>
    public static bool IsActive(Channel channel, ChannelHealth health, DateTimeOffset now) =>
        channel.State == ChannelState.Active && (health.NewestEntry is null || health.NewestEntry > now.AddDays(-30));

    /// <summary>
    /// Whether a place still brings something. An account on Bluesky or Mastodon stands in for someone's X, and many were given
    /// up, so it has 60 days. A feed or a site has a year, as many good ones are slow.
    /// </summary>
    public static bool Works(ChannelKind kind, DateTimeOffset? lastPost, DateTimeOffset now) => lastPost > now.AddDays(IsAccount(kind) ? -60 : -365);

    public static bool IsAccount(ChannelKind kind) => kind is ChannelKind.Bluesky or ChannelKind.Mastodon;
}
