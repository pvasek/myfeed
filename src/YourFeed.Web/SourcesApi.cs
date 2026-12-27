using System.Xml;
using YourFeed.Channels.Sources;
using YourFeed.Core;
using YourFeed.Core.Access;
using YourFeed.Core.Fetching;
using YourFeed.Core.Importing;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;

namespace YourFeed.Web;

/// <summary>The Sources page over HTTP.</summary>
public static class SourcesApi
{
    public sealed record Wanted(string? kind, string? address, string? title, string? personId);

    public sealed record Change(string? title, bool? isDigest);

    public sealed record Given(string? site);

    public sealed record Switch(bool on);

    private static readonly Dictionary<string, ChannelKind> Addable = new()
    {
        ["Feed"] = ChannelKind.Feed, ["Site"] = ChannelKind.Site, ["Bluesky"] = ChannelKind.Bluesky, ["Mastodon"] = ChannelKind.Mastodon,
    };

    public static void MapSources(this WebApplication app)
    {
        app.MapGet("/api/sources", async (SourcesDesk desk, SuggestionDesk suggestions, PreferencesDesk preferences, XDesk x, KeysDesk keys, ArchiveDesk archive, IDocumentStore store, TimeProvider clock, CancellationToken ct) =>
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
            return new
            {
                X = new { HasToken = await HasTokenAsync(keys, ct), (await x.GetAsync(ct)).IsLimitReached },
                CanUndo = (await archive.CanUndoAsync(ct))?.ToString(),
                Queued = (await suggestions.QueueAsync(ct)).Count,
                People = page.People.Select(p => new { p.Person.Id, p.Person.Name, Handle = p.Person.XHandle, Weight = NameOf(set.People, p.Person.Id), Channels = p.Channels.Select(ViewOf) }),
                Others = page.Others.Select(ViewOf),
                Suggestions = (await suggestions.WaitingAsync(ct)).Select(s => new
                    { s.Id, s.Handle, Kind = s.Kind.ToString(), s.Address, s.Title, s.Evidence, s.IsStrong, s.LastPost, s.IsMirror, s.Replaces }),
            };
        });

        app.MapPost("/api/sources/add", async (TuningApi.Text body, SourceAdder adder, KeysDesk keys, CancellationToken ct) =>
        {
            try
            {
                var added = await adder.AddAsync(body.text ?? "", await HasTokenAsync(keys, ct), ct);
                return Results.Ok(new
                {
                    Kind = added.Kind.ToString(), added.Handles, added.Ignored, added.ToDecide,
                    Found = added.Found.Select(f => new { f.Address, f.Title, f.IsFollowed, Latest = f.Latest.Select(e => new { e.Title, e.Published }) }),
                    Also = added.Also.Select(s => new { Kind = s.Kind.ToString(), s.Address, s.Title }),
                });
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
        app.MapPost("/api/sources/import", async (TuningApi.Text body, SubscriptionImport import, CancellationToken ct) =>
        {
            try
            {
                var (added, skipped) = await import.ImportAsync(body.text ?? "", ct);
                return Results.Ok(new { Added = added, Skipped = skipped });
            }
            catch (XmlException)
            {
                return Results.Json(new { error = "That is not an OPML file. Other readers offer one as an export of your subscriptions." }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        });
        app.MapPut("/api/sources/channels/{id}", async (string id, Change body, SourcesDesk desk, CancellationToken ct) =>
        {
            var done = (body.title is null || await desk.RenameAsync(id, body.title, ct)) && (body.isDigest is null || await desk.SetDigestAsync(id, body.isDigest.Value, ct));
            return done ? Results.NoContent() : Results.NotFound();
        });
        app.MapDelete("/api/sources/channels/{id}", async (string id, SourcesDesk desk, CancellationToken ct) =>
            await desk.RemoveAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapDelete("/api/sources/people/{id}", async (string id, SourcesDesk desk, CancellationToken ct) =>
            await desk.RemovePersonAsync(id, ct) ? Results.NoContent() : Results.NotFound());
        app.MapPut("/api/sources/people/{id}/x", async (string id, Switch body, SourcesDesk sources, XDesk x, CancellationToken ct) =>
        {
            if (await HandleOfAsync(id, sources, ct) is not { } handle) return Results.NotFound();
            await (body.on ? x.AddAsync(handle, ct) : x.RemoveAsync(handle, ct));
            return Results.NoContent();
        });
        app.MapPost("/api/sources/people/{id}/resolve", async (string id, Given body, SourcesDesk sources, SuggestionDesk desk, Resolver resolver, KeysDesk keys, CancellationToken ct) =>
        {
            if (await HandleOfAsync(id, sources, ct) is not { } handle) return Results.NotFound();
            var found = await resolver.ResolveAsync(handle, string.IsNullOrWhiteSpace(body.site) ? null : body.site, ct: ct);
            var (followed, waiting) = await desk.TakeAsync(found, await HasTokenAsync(keys, ct), ct);
            return Results.Ok(new { Followed = followed.Count, ToDecide = waiting.Count });
        });
        app.MapPost("/api/sources/suggestions/{id}/confirm", async (string id, SuggestionDesk desk, CancellationToken ct) =>
            await desk.ConfirmAsync(id, ct) ? Results.NoContent() : Results.NotFound());
        app.MapPost("/api/sources/suggestions/{id}/reject", async (string id, SuggestionDesk desk, CancellationToken ct) =>
            await desk.RejectAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapGet("/api/sources/x", async (XDesk desk, KeysDesk keys, IDocumentStore store, CancellationToken ct) =>
        {
            var x = await desk.GetAsync(ct);
            return new
            {
                People = x.Handles.Count, x.MonthlyLimit, x.PerDay, x.Spent, x.IsLimitReached, HasToken = await HasTokenAsync(keys, ct),
                Nitter = ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).Nitter.On,
            };
        });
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

    private static async Task<bool> HasTokenAsync(KeysDesk keys, CancellationToken ct) => await keys.ReadAsync(Service.X, ct) is not null;

    private static async Task<string?> HandleOfAsync(string id, SourcesDesk sources, CancellationToken ct) =>
        (await sources.PageAsync(ct)).People.FirstOrDefault(p => p.Person.Id == id)?.Person.XHandle;

    private static string? NameOf(IReadOnlyDictionary<string, Weight> weights, string id) => weights.TryGetValue(id, out var weight) ? weight.ToString() : null;
}
