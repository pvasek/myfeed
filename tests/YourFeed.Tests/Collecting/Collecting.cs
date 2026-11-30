using Microsoft.Extensions.Time.Testing;
using YourFeed.Channels;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Storage;

namespace YourFeed.Tests.Collecting;

/// <summary>A collector over a temporary folder, a fake internet and a clock the test controls.</summary>
public sealed class CollectingWorld : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("yourfeed-test-").FullName;

    public CollectingWorld() => Store = new FolderDocumentStore(_folder, Clock);

    public IDocumentStore Store { get; set; }
    public FakeWeb Web { get; } = new();
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));

    public async Task<Channel> Follow(string address, string title = "Example")
    {
        var channel = new Channel(Channel.IdFor(ChannelKind.Feed, address), ChannelKind.Feed, address, title);
        await Store.UpdateAsync<ChannelList>(Documents.Channels, list => new ChannelList([.. list?.Channels ?? [], channel]));
        return channel;
    }

    public Task<RunSummary> Collect() =>
        new CollectionRun(Store, [new FeedReader(Web)], Clock).RunAsync();

    public async Task<IReadOnlyList<Item>> Items() =>
        await new ItemLog(Store).ReadAsync(DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime).AddDays(-400), DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime));

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}

public static class Feeds
{
    public static string Rss(params (string Id, string Title, string Date)[] entries) => $"""
        <?xml version="1.0"?><rss version="2.0"><channel><title>Example</title><link>https://example.com/</link>
        {string.Concat(entries.Select(e => $"<item><guid>{e.Id}</guid><title>{e.Title}</title><link>https://example.com/{e.Id}</link><pubDate>{e.Date}</pubDate><description>About {e.Title}</description></item>"))}
        </channel></rss>
        """;
}
