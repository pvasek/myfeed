using YourFeed.Core;
using YourFeed.Storage;

namespace YourFeed.Web;

/// <summary>How collecting is going.</summary>
public sealed class StatusPage(IDocumentStore store)
{
    public async Task<object> GetAsync(CancellationToken ct)
    {
        var channels = (await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty;
        var health = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        return new
        {
            LastRun = (await store.ReadAsync<RunSummary>(Documents.LastRun, ct))?.Value,
            Failing = channels.Channels
                .Select(c => (Channel: c, Health: health.Of(c.Id)))
                .Where(c => c.Channel.State == ChannelState.Active && c.Health.Failures > 0)
                .OrderByDescending(c => c.Health.Failures)
                .Select(c => new { c.Channel.Title, c.Channel.Address, Reason = c.Health.LastError, c.Health.Failures, c.Health.LastSuccess }),
        };
    }
}
