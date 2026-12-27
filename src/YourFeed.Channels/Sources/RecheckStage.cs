using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Channels.Sources;

/// <summary>
/// Puts accounts aside that no longer work. Once a month, looks again for people who aren't covered, and brings back what had
/// been put aside and posts again. The work is spread over the runs of a month, and doesn't ask Claude, which would cost more
/// than it brings.
/// </summary>
public sealed class RecheckStage(IWebFetcher web, IDocumentStore store, Resolver resolver, SuggestionDesk desk, TimeProvider clock, bool hasXToken)
{
    private const int RunsInMonth = 30 * 12;

    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var sources = new SourcesDesk(store, clock);
        await sources.PutAsideAsync(ct);
        var page = await sources.PageAsync(ct);
        var looked = (await store.ReadAsync<LookedAt>(Documents.Rechecks, ct))?.Value ?? LookedAt.Empty;

        var people = page.People.Where(p => !p.IsCovered && p.Person.XHandle is not null).Select(p => p.Person).ToList();
        foreach (var person in looked.Due(people, p => p.Id, now).Take(Share(people.Count)).ToList())
        {
            await desk.TakeAsync(await resolver.ResolveAsync(person.XHandle!, askClaude: false, ct: ct), hasXToken, ct);
            await LookedAt.MarkAsync(store, Documents.Rechecks, person.Id, now, ct);
        }

        var removed = ((await store.ReadAsync<PeopleList>(Documents.People, ct))?.Value ?? PeopleList.Empty).People.Where(p => p.IsRemoved).Select(p => p.Id).ToHashSet();
        var dormant = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels
            .Where(c => c.State == ChannelState.Dormant && !removed.Contains(c.PersonId ?? "")).ToList();
        foreach (var channel in looked.Due(dormant, c => c.Id, now).Take(Share(dormant.Count)).ToList())
        {
            if (Coverage.Works(channel.Kind, await LastPostAsync(channel, ct), now)) await sources.BringBackAsync([channel.Id], ct);
            await LookedAt.MarkAsync(store, Documents.Rechecks, channel.Id, now, ct);
        }
    }

    private static int Share(int all) => (all + RunsInMonth - 1) / RunsInMonth;

    private async Task<DateTimeOffset?> LastPostAsync(Channel channel, CancellationToken ct)
    {
        try
        {
            var entries = channel.Kind == ChannelKind.Feed
                ? (await new FeedReader(web).FetchAsync(channel, new FetchCursor(), ct)).Entries
                : await new AccountFinder(web, store).ReadAsync(channel.Kind, channel.Address, ct);
            return entries.Select(e => e.Published).Max();
        }
        catch (FetchException)
        {
            return null;
        }
    }
}
