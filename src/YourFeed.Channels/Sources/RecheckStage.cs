using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Channels.Sources;

/// <summary>
/// Once a month, looks again for people who aren't covered, and at channels that had gone silent. The work is spread over
/// the runs of a month, and doesn't ask Claude, which would cost more than it brings.
/// </summary>
public sealed class RecheckStage(IWebFetcher web, IDocumentStore store, Resolver resolver, SuggestionDesk desk, TimeProvider clock)
{
    private const int RunsInMonth = 30 * 12;

    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var page = await new SourcesDesk(store, clock).PageAsync(ct);
        var looked = (await store.ReadAsync<LookedAt>(Documents.Rechecks, ct))?.Value ?? LookedAt.Empty;

        var people = page.People.Where(p => !p.IsCovered && p.Person.XHandle is not null).Select(p => p.Person).ToList();
        foreach (var person in looked.Due(people, p => p.Id, now).Take(Share(people.Count)).ToList())
        {
            await desk.AddAsync(await resolver.ResolveAsync(person.XHandle!, askClaude: false, ct: ct), ct);
            await LookedAt.MarkAsync(store, Documents.Rechecks, person.Id, now, ct);
        }

        var handles = page.People.ToDictionary(p => p.Person.Id, p => p.Person.XHandle ?? "");
        var dormant = page.People.SelectMany(p => p.Channels).Concat(page.Others).Select(c => c.Channel).Where(c => c.State == ChannelState.Dormant).ToList();
        foreach (var channel in looked.Due(dormant, c => c.Id, now).Take(Share(dormant.Count)).ToList())
        {
            if (await LastPostAsync(channel, ct) is { } last && last > now.AddDays(-30))
                await desk.AddAsync([new Suggestion(Suggestion.IdFor(channel.PersonId ?? "", channel.Id), handles.GetValueOrDefault(channel.PersonId ?? "", ""), channel.Kind,
                    channel.Address, channel.Title, "It had been silent and is posting again.", true) { LastPost = last, IsActive = true, IsMirror = channel.IsMirror }], ct);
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
