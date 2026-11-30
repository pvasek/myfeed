using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;

namespace YourFeed.Channels;

/// <summary>Reads feeds.</summary>
public sealed class FeedReader(IWebFetcher web) : IChannelReader
{
    public ChannelKind Kind => ChannelKind.Feed;

    public async Task<FetchResult> FetchAsync(Channel channel, FetchCursor since, CancellationToken ct = default)
    {
        var response = await web.FetchAsync(new SourceRequest(new Uri(channel.Address), since.ETag, since.LastModified), ct);
        return response.IsUnchanged
            ? new FetchResult([], since, Unchanged: true)
            : new FetchResult(FeedParser.Parse(response.Body, response.Address), new FetchCursor(response.ETag, response.LastModified)) { MovedTo = response.MovedTo };
    }
}
