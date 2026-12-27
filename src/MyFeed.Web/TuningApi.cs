using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Reading;
using MyFeed.Core.Sources;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Web;

/// <summary>Weights, topics, length, what was learned, archiving and spending over HTTP.</summary>
public static class TuningApi
{
    public sealed record WeightChange(string? weight);

    public sealed record Value(string? value);

    public sealed record Number(decimal value);

    public sealed record TopicChange(string? name, string? weight);

    public sealed record Text(string? text);

    public static void MapTuning(this WebApplication app)
    {
        app.MapGet("/api/tuning", async (PreferencesDesk preferences, LearnedDesk learned, SettingsDesk settings, CancellationToken ct) =>
        {
            var set = await preferences.GetAsync(ct);
            return new
            {
                Topics = (await preferences.TopicsAsync(ct)).Select(t => new { t.Id, t.Name, Weight = t.Weight.ToString() }),
                HowMuch = set.HowMuch.ToString(), set.PerPerson, set.EditionHour, Learned = await learned.SentencesAsync(ct),
                Limit = (await settings.GetAsync(ct)).MonthlyLimit, Steps = await settings.ChoicesAsync(ct),
            };
        });

        app.MapPost("/api/tuning/topics", async (TopicChange body, PreferencesDesk desk, CancellationToken ct) =>
            await desk.AddTopicAsync(body.name ?? "", ct) is null ? Results.Conflict() : Results.NoContent());
        app.MapPut("/api/tuning/topics/{id}", async (string id, TopicChange body, PreferencesDesk desk, CancellationToken ct) =>
            !TryWeight(body.weight, out var weight) || weight is null ? Results.BadRequest()
            : await desk.ChangeTopicAsync(id, body.name ?? "", weight.Value, ct) ? Results.NoContent() : Results.NotFound());
        app.MapDelete("/api/tuning/topics/{id}", async (string id, PreferencesDesk desk, CancellationToken ct) =>
            await desk.RemoveTopicAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapPut("/api/tuning/how-much", async (Value body, PreferencesDesk desk, CancellationToken ct) =>
        {
            if (!Enum.TryParse<HowMuch>(body.value, out var much) || !Enum.IsDefined(much)) return Results.BadRequest();
            await desk.SetHowMuchAsync(much, ct);
            return Results.NoContent();
        });
        app.MapPut("/api/tuning/per-person", async (Number body, PreferencesDesk desk, CancellationToken ct) =>
            body.value is >= 1 and <= PreferencesDesk.MostPerPerson && await desk.SetPerPersonAsync((int)body.value, ct) ? Results.NoContent() : Results.BadRequest());

        app.MapPut("/api/tuning/edition-hour", async (Number body, PreferencesDesk desk, CancellationToken ct) =>
            body.value == Math.Truncate(body.value) && body.value is >= 0 and < 24 && await desk.SetEditionHourAsync((int)body.value, ct) ? Results.NoContent() : Results.BadRequest());

        app.MapGet("/api/edition/build", (Visitor visitor, EditionBuilds builds) => new { State = builds.Of(visitor.UserId).ToString() });
        app.MapPost("/api/edition/build", (Visitor visitor, EditionBuilds builds) =>
        {
            builds.Start(visitor.UserId);
            return Results.Accepted();
        });

        app.MapPut("/api/tuning/learned/{id}", async (string id, Text body, LearnedDesk desk, CancellationToken ct) =>
            await desk.EditAsync(id, body.text ?? "", ct) ? Results.NoContent() : Results.NotFound());
        app.MapDelete("/api/tuning/learned/{id}", async (string id, LearnedDesk desk, CancellationToken ct) =>
            await desk.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapPut("/api/tuning/limit", async (Number body, SettingsDesk desk, CancellationToken ct) =>
            await desk.SetLimitAsync(body.value, ct) ? Results.NoContent() : Results.BadRequest());
        app.MapPut("/api/tuning/models/{step}", async (string step, Value body, SettingsDesk desk, CancellationToken ct) =>
            await desk.SetModelAsync(step, body.value ?? "", ct) ? Results.NoContent() : Results.BadRequest());

        app.MapPut("/api/sources/people/{id}/weight", async (string id, WeightChange body, SourcesDesk sources, PreferencesDesk desk, CancellationToken ct) =>
        {
            if (!TryWeight(body.weight, out var weight)) return Results.BadRequest();
            if ((await sources.PageAsync(ct)).People.All(p => p.Person.Id != id)) return Results.NotFound();
            await desk.SetPersonAsync(id, weight, ct);
            return Results.NoContent();
        });
        app.MapPut("/api/sources/channels/{id}/weight", async (string id, WeightChange body, IDocumentStore store, PreferencesDesk desk, CancellationToken ct) =>
        {
            if (!TryWeight(body.weight, out var weight)) return Results.BadRequest();
            if (((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels.All(c => c.Id != id)) return Results.NotFound();
            await desk.SetChannelAsync(id, weight, ct);
            return Results.NoContent();
        });

        app.MapPost("/api/sources/archive-dead", async (ArchiveDesk desk, CancellationToken ct) => new { Archived = await desk.ArchiveDeadAsync(ct) });
        app.MapPost("/api/sources/remove-dead", async (ArchiveDesk desk, CancellationToken ct) => new { Removed = await desk.RemoveDeadAsync(ct) });
        app.MapPost("/api/sources/archive-dead/undo", async (ArchiveDesk desk, CancellationToken ct) => new { Restored = await desk.UndoAsync(ct) });
        app.MapPost("/api/sources/channels/{id}/archive", async (string id, ArchiveDesk desk, CancellationToken ct) =>
            await desk.ArchiveAsync(id, ct) ? Results.NoContent() : Results.NotFound());
        app.MapPost("/api/sources/channels/{id}/restore", async (string id, ArchiveDesk desk, CancellationToken ct) =>
            await desk.RestoreAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        app.MapPut("/api/feedback/{id}", async (string id, Number body, ReadingDesk desk, CancellationToken ct) =>
            body.value is (-1 or 0 or 1) && await desk.FeedbackAsync(id, (int)body.value, ct) ? Results.NoContent() : Results.BadRequest());
    }

    /// <summary>Nothing stands for no setting.</summary>
    private static bool TryWeight(string? text, out Weight? weight)
    {
        weight = Enum.TryParse<Weight>(text, out var w) && Enum.IsDefined(w) ? w : null;
        return text is null || weight is not null;
    }
}
