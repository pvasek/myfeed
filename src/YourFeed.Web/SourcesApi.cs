using YourFeed.Channels.Sites;
using YourFeed.Channels.Social;
using YourFeed.Channels.Sources;
using YourFeed.Core;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;

namespace YourFeed.Web;

/// <summary>The Sources page over HTTP.</summary>
public static class SourcesApi
{
    public sealed record Wanted(string? kind, string? address, string? title, string? personId);

    public sealed record Change(string? title, bool? isDigest);

    public sealed record Handles(string? text, string? site);

    public sealed record Switch(bool on);

    private static readonly Dictionary<string, ChannelKind> Addable = new()
    {
        ["Feed"] = ChannelKind.Feed, ["Site"] = ChannelKind.Site, ["Bluesky"] = ChannelKind.Bluesky, ["Mastodon"] = ChannelKind.Mastodon,
    };

    public static void MapSources(this WebApplication app)
    {
        app.MapGet("/api/sources", async (SourcesDesk desk, SuggestionDesk suggestions, PreferencesDesk preferences, XDesk x, IConfiguration configuration, IDocumentStore store, TimeProvider clock, CancellationToken ct) =>
        {
            var set = await preferences.GetAsync(ct);
            var counts = (await store.ReadAsync<SourceCounts>(Documents.Counts, ct))?.Value ?? SourceCounts.Empty;
            var now = clock.GetUtcNow();
            object ViewOf(ChannelView c) => new
            {
                c.Channel.Id, Kind = c.Channel.Kind.ToString(), c.Channel.Address, c.Channel.Title, State = c.Channel.State.ToString(), c.Channel.IsMirror, c.Channel.IsDigest,
                c.Channel.Labels, LastPost = c.Health.NewestEntry, c.Health.Failures, c.Health.LastError, Weight = NameOf(set.Channels, c.Channel.Id),
                counts.Of(c.Channel.Id).Received, counts.Of(c.Channel.Id).Kept, Suggested = counts.Of(c.Channel.Id).Suggested?.ToString(),
                Group = ChannelHealthGroups.Of(c.Health, now).ToString(), IsUnusuallySilent = ChannelHealthGroups.IsUnusuallySilent(c.Health, now),
            };
            var page = await desk.PageAsync(ct);
            var onX = await x.GetAsync(ct);
            return new
            {
                X = new { onX.Handles, onX.MonthlyLimit, onX.PerDay, onX.Spent, HasToken = XReader.TokenOf(configuration["X:BearerToken"]) is not null },
                CanUndoArchive = (await store.ReadAsync<LastArchive>(Documents.LastArchive, ct))?.Value.Channels.Count > 0,
                page.Covered, page.NotCovered, Queued = (await suggestions.QueueAsync(ct)).Count,
                Nitter = ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).Nitter.On,
                People = page.People.Select(p => new { p.Person.Id, p.Person.Name, Handle = p.Person.XHandle, p.IsCovered, Weight = NameOf(set.People, p.Person.Id), Channels = p.Channels.Select(ViewOf) }),
                Others = page.Others.Select(ViewOf),
                Suggestions = (await suggestions.WaitingAsync(ct)).Select(s => new
                    { s.Id, s.Handle, Kind = s.Kind.ToString(), s.Address, s.Title, s.Evidence, s.IsStrong, s.LastPost, s.IsActive, s.IsMirror, s.Replaces }),
            };
        });

        app.MapPost("/api/sources/preview", async (Wanted body, FeedFinder feeds, AccountFinder accounts, SiteReader sites, IDocumentStore store, CancellationToken ct) =>
        {
            if (!Addable.TryGetValue(body.kind ?? "", out var kind)) return Results.BadRequest();
            var address = body.address ?? "";
            try
            {
                IReadOnlyList<FoundFeed> found = kind switch
                {
                    ChannelKind.Feed => (await feeds.PreviewAsync(address, ct)).Feeds,
                    ChannelKind.Site => [await SiteAsync(address, sites, store, ct)],
                    _ => [await accounts.PreviewAsync(kind, address, ct)],
                };
                return Results.Ok(new { Feeds = found.Select(f => new { f.Address, f.Title, f.IsFollowed, Latest = f.Latest.Select(e => new { e.Title, e.Published }) }) });
            }
            catch (FetchException e)
            {
                return Results.Json(new { error = e.Message }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        });

        app.MapPost("/api/sources/channels", async (Wanted body, SourcesDesk desk, CancellationToken ct) =>
        {
            if (!Addable.TryGetValue(body.kind ?? "", out var kind)) return Results.BadRequest();
            if (body.personId is not null && (await desk.PageAsync(ct)).People.All(p => p.Person.Id != body.personId)) return Results.BadRequest();
            var added = await desk.AddAsync(new NewChannel(kind, body.address ?? "", body.title ?? "") { PersonId = body.personId }, ct);
            return added ? Results.NoContent() : Results.Conflict();
        });
        app.MapPut("/api/sources/channels/{id}", async (string id, Change body, SourcesDesk desk, CancellationToken ct) =>
        {
            var done = (body.title is null || await desk.RenameAsync(id, body.title, ct)) && (body.isDigest is null || await desk.SetDigestAsync(id, body.isDigest.Value, ct));
            return done ? Results.NoContent() : Results.NotFound();
        });
        app.MapDelete("/api/sources/channels/{id}", async (string id, SourcesDesk desk, CancellationToken ct) =>
            await desk.RemoveAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapPost("/api/sources/people", async (Handles body, SuggestionDesk desk, Resolver resolver, CancellationToken ct) =>
        {
            var people = await desk.AddHandlesAsync(body.text ?? "", ct);
            if (people.Count != 1)
            {
                await desk.EnqueueAsync([.. people.Select(p => p.XHandle!)], ct);
                return Results.Ok(new { Added = people.Count, Queued = people.Count, Found = 0 });
            }
            var found = await resolver.ResolveAsync(people[0].XHandle!, Given(body.site), ct: ct);
            await desk.AddAsync(found, ct);
            return Results.Ok(new { Added = 1, Queued = 0, Found = found.Count });
        });
        app.MapPost("/api/sources/people/{id}/resolve", async (string id, Handles body, SourcesDesk sources, SuggestionDesk desk, Resolver resolver, CancellationToken ct) =>
        {
            if ((await sources.PageAsync(ct)).People.FirstOrDefault(p => p.Person.Id == id)?.Person.XHandle is not { } handle) return Results.NotFound();
            var found = await resolver.ResolveAsync(handle, Given(body.site), ct: ct);
            await desk.AddAsync(found, ct);
            return Results.Ok(new { Found = found.Count });
        });
        app.MapPost("/api/sources/suggestions/{id}/confirm", async (string id, SuggestionDesk desk, CancellationToken ct) =>
            await desk.ConfirmAsync(id, ct) ? Results.NoContent() : Results.NotFound());
        app.MapPost("/api/sources/suggestions/{id}/reject", async (string id, SuggestionDesk desk, CancellationToken ct) =>
            await desk.RejectAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapPost("/api/sources/x", async (Handles body, XDesk desk, CancellationToken ct) => new { Ignored = await desk.SetHandlesAsync(body.text ?? "", ct) });
        app.MapPut("/api/sources/x/limit", async (TuningApi.Number body, XDesk desk, CancellationToken ct) =>
            await desk.SetLimitAsync(body.value, ct) ? Results.NoContent() : Results.BadRequest());
        app.MapPut("/api/sources/x/per-day", async (TuningApi.Number body, XDesk desk, CancellationToken ct) =>
            body.value is >= 1 and <= 1000 && await desk.SetPerDayAsync((int)body.value, ct) ? Results.NoContent() : Results.BadRequest());

        app.MapPut("/api/sources/nitter", async (Switch body, IDocumentStore store, CancellationToken ct) =>
        {
            await store.UpdateAsync<Settings>(Documents.Settings, s => (s ?? new Settings()) with { Nitter = (s ?? new Settings()).Nitter with { On = body.on } }, ct);
            return Results.NoContent();
        });
    }

    private static string? Given(string? site) => string.IsNullOrWhiteSpace(site) ? null : site;

    private static async Task<FoundFeed> SiteAsync(string typed, SiteReader sites, IDocumentStore store, CancellationToken ct)
    {
        var address = FeedFinder.AddressOf(typed) ?? throw new FetchException("That is not a web address.");
        var posts = await sites.PostsAsync(address, ct);
        var id = Channel.IdFor(ChannelKind.Site, address.AbsoluteUri);
        var channels = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels;
        return new FoundFeed(address.AbsoluteUri, address.Host, [.. posts.Take(20)], channels.Any(c => c.Id == id && c.State == ChannelState.Active));
    }

    private static string? NameOf(IReadOnlyDictionary<string, Weight> weights, string id) => weights.TryGetValue(id, out var weight) ? weight.ToString() : null;
}
