namespace YourFeed.Core.Sources;

public static class Coverage
{
    /// <summary>Read, and with a post in the last 30 days as far as is known.</summary>
    public static bool IsActive(Channel channel, ChannelHealth health, DateTimeOffset now) =>
        channel.State == ChannelState.Active && (health.NewestEntry is null || health.NewestEntry > now.AddDays(-30));
}
