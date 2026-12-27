using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Channels.Social;

/// <summary>
/// Reads X through public Nitter instances, for people who can't be read anywhere else. The instances are run by
/// volunteers, so it asks rarely and one at a time, and leaves an instance alone for a day once it fails.
/// </summary>
public sealed partial class NitterReader(IWebFetcher web, IDocumentStore store, TimeProvider clock, Func<TimeSpan, Task> wait) : IChannelReader
{
    private static readonly TimeSpan BetweenRequests = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SkipFor = TimeSpan.FromHours(24);
    private readonly SemaphoreSlim _one = new(1);

    public ChannelKind Kind => ChannelKind.Nitter;

    public TimeSpan? Interval => TimeSpan.FromHours(12);

    /// <summary>Nothing unless it is switched on.</summary>
    public static async Task<IReadOnlyList<Channel>> ChannelsAsync(IDocumentStore store, TimeProvider clock, CancellationToken ct = default)
    {
        var settings = (await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings();
        if (!settings.Nitter.On) return [];
        var health = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        var covered = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels
            .Where(c => Coverage.IsActive(c, health.Of(c.Id), clock.GetUtcNow())).Select(c => c.PersonId).Concat(settings.X.Handles.Select(Person.IdFor)).ToHashSet();
        return [.. ((await store.ReadAsync<PeopleList>(Documents.People, ct))?.Value ?? PeopleList.Empty).People
            .Where(p => !p.IsRemoved && !covered.Contains(p.Id)).Select(NitterChannel.For).OfType<Channel>()];
    }

    public async Task<FetchResult> FetchAsync(Channel channel, FetchCursor since, CancellationToken ct = default)
    {
        var handle = new Uri(channel.Address).Segments[^1];
        await _one.WaitAsync(ct);
        try
        {
            var instances = ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).Nitter.Instances;
            foreach (var instance in instances)
            {
                var skipped = (await store.ReadAsync<NitterState>(Documents.Nitter, ct))?.Value ?? NitterState.Empty;
                if (skipped.SkipUntil.TryGetValue(instance, out var until) && until > clock.GetUtcNow()) continue;
                if (!Uri.TryCreate($"https://{instance}/{handle}/rss", UriKind.Absolute, out var address) || address.Host != instance.ToLowerInvariant()) continue;

                await wait(BetweenRequests);
                try
                {
                    var response = await web.FetchAsync(new SourceRequest(address), ct);
                    var entries = FeedParser.Parse(response.Body, response.Address);
                    if (entries.Any(e => e.Title.Contains("not yet whitelisted", StringComparison.OrdinalIgnoreCase))) throw new FetchException("The instance refused.");
                    return new FetchResult(Posts.ToEntries(entries.Select(e => PostOf(e, handle, instance)).OfType<Post>()), since);
                }
                catch (FetchException)
                {
                    await store.UpdateAsync<NitterState>(Documents.Nitter, current => new NitterState(
                        new Dictionary<string, DateTimeOffset>((current ?? NitterState.Empty).SkipUntil) { [instance] = clock.GetUtcNow() + SkipFor }), ct);
                }
            }
        }
        finally { _one.Release(); }
        throw new FetchException("No Nitter instance answered.");
    }

    private static Post? PostOf(Entry e, string handle, string instance)
    {
        if (e.Title.StartsWith("RT by ", StringComparison.Ordinal) || e.Title.StartsWith("R to ", StringComparison.Ordinal)) return null;
        if (StatusId().Match(e.Link ?? e.SourceId) is not { Success: true } m) return null;
        var id = m.Groups[1].Value;
        var link = new HtmlParser().ParseDocument(e.Html ?? "").QuerySelectorAll("a[href]")
            .Select(a => PlainText.WebLink(a.GetAttribute("href")))
            .FirstOrDefault(l => l is not null && new Uri(l).Host is var host && host != instance && host is not ("x.com" or "twitter.com"));
        return new Post(id, id, e.Excerpt == "" ? e.Title : e.Excerpt, e.Published, $"https://x.com/{handle}/status/{id}") { Link = link };
    }

    [GeneratedRegex(@"/status/(\d+)")]
    private static partial Regex StatusId();
}
