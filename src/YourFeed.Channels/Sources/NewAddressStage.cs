using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;

namespace YourFeed.Channels.Sources;

/// <summary>Looks for the new address of feeds that have moved. A domain may have a new owner, so nothing changes without confirmation.</summary>
public sealed class NewAddressStage(IWebFetcher web, IDocumentStore store, TimeProvider clock)
{
    private const int PerRun = 5;
    private const int DaysBack = 120;

    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var health = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        var channels = (await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty;
        var moved = channels.Channels.Where(c => c is { State: ChannelState.Active, Kind: ChannelKind.Feed }
            && (health.Of(c.Id).MovedTo is not null || ChannelHealthGroups.Of(health.Of(c.Id), now) == HealthGroup.Broken));
        var looked = (await store.ReadAsync<LookedAt>(Documents.Moves, ct))?.Value ?? LookedAt.Empty;

        foreach (var channel in looked.Due(moved, c => c.Id, now).Take(PerRun).ToList())
        {
            await new SuggestionDesk(store, clock).AddAsync(await FindAsync(channel, health.Of(channel.Id).MovedTo, now, ct), ct);
            await LookedAt.MarkAsync(store, Documents.Moves, channel.Id, now, ct);
        }
    }

    private async Task<IReadOnlyList<Suggestion>> FindAsync(Channel channel, string? movedTo, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<FoundFeed> feeds;
        try { feeds = (await new FeedFinder(web, store).PreviewAsync(movedTo ?? new Uri(new Uri(channel.Address), "/").AbsoluteUri, ct)).Feeds; }
        catch (FetchException) { return []; }

        var rejected = (await store.ReadAsync<Rejections>(Documents.Rejections, ct))?.Value ?? Rejections.Empty;
        var people = ((await store.ReadAsync<PeopleList>(Documents.People, ct))?.Value ?? PeopleList.Empty).People;
        var handle = people.FirstOrDefault(p => p.Id == channel.PersonId)?.XHandle ?? "";
        feeds = [.. feeds.Where(f => WebAddress.Key(f.Address) != WebAddress.Key(channel.Address) && !rejected.Has(handle, ChannelKind.Feed, f.Address))];
        if (feeds.Count == 0) return [];

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var collected = (await new ItemLog(store).ReadAsync(today.AddDays(-DaysBack), today, ct)).Where(i => i.ChannelId == channel.Id).Select(i => i.Title).ToHashSet();
        return [.. feeds.Select(f =>
        {
            var common = f.Latest.Count(e => collected.Contains(e.Title));
            var isSameTitle = string.Equals(f.Title, channel.Title, StringComparison.OrdinalIgnoreCase);
            var where = movedTo is not null ? $"“{channel.Title}” says it has moved here for good." : $"“{channel.Title}” can’t be read any more, and its site offers this feed.";
            var evidence = common > 0 ? $"It lists {common} post{(common == 1 ? "" : "s")} collected from the old address."
                : isSameTitle ? "It has the same title." : "Nothing connects it to the old one, so look before you confirm.";
            var last = f.Latest.Select(e => e.Published).Max();
            return new Suggestion(Suggestion.IdFor(handle, "replace " + channel.Id + " " + f.Address), handle, ChannelKind.Feed, f.Address, f.Title, where + " " + evidence, common > 0 || isSameTitle)
            { Replaces = channel.Id, LastPost = last, IsActive = last > now.AddDays(-30) };
        })];
    }
}
