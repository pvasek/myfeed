using System.Globalization;
using System.Text.Json;
using MyFeed.Core.Asking;
using MyFeed.Core.Editing;
using MyFeed.Core.Reading;

namespace MyFeed.Web;

/// <summary>The reading module over HTTP.</summary>
public static class ReadingApi
{
    public sealed record Newest(DateTimeOffset? newest);

    public sealed record Question(string? question);

    public static void MapReading(this WebApplication app)
    {
        app.MapGet("/api/front", async (ReadingDesk desk, CancellationToken ct) =>
        {
            var page = await desk.FrontAsync(ct);
            return new
            {
                Tiles = page.Tiles.Select(ViewOf), page.Newest, page.CanUndo, page.Saved,
                LeftOut = page.LeftOut.Select(i => new { i.Item.ItemId, i.Item.Title, i.Item.Link, i.Item.Outlet, i.Item.Reason, i.Item.Category, i.IsKept, i.IsRead }),
                Days = page.Days.Select(d => new { Date = DateOf(d.Date), d.Stories }),
            };
        });
        app.MapPost("/api/visit", async (Newest body, ReadingDesk desk, CancellationToken ct) =>
        {
            await desk.VisitAsync(body.newest, ct);
            return Results.NoContent();
        });
        app.MapPost("/api/read", async (Newest body, ReadingDesk desk, CancellationToken ct) =>
        {
            if (body.newest is { } newest) await desk.MarkReadAsync(newest, ct);
            return Results.NoContent();
        });
        app.MapPost("/api/read/undo", async (ReadingDesk desk, CancellationToken ct) =>
        {
            await desk.UndoAsync(ct);
            return Results.NoContent();
        });

        app.MapGet("/api/days/{date}", async (string date, ReadingDesk desk, CancellationToken ct) =>
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return Results.NotFound();
            var page = await desk.DayAsync(day, ct);
            return Results.Ok(new { Date = DateOf(page.Date), Tiles = page.Tiles.Select(ViewOf), page.Items });
        });

        app.MapGet("/api/stories/{id}", async (string id, ReadingDesk desk, ExplainerDesk explainers, CancellationToken ct) =>
        {
            if (await desk.StoryAsync(id, ct) is not { } page) return Results.NotFound();
            var (explainer, isDue) = await explainers.FindAsync(page.Story, ct);
            return Results.Ok(new
            {
                page.Story.Id, page.Story.Title, page.Story.Subtitle, page.Story.Topic, page.Story.Developing, page.Story.NeedsAction, page.Story.Image,
                page.Story.Updated, Summary = page.Story.Summary?.Text, FromExcerpts = page.Story.Summary?.FromExcerpts ?? false, page.IsSaved, page.Feedback, page.Why,
                Explainer = explainer, ExplainerIsDue = isDue,
                Sources = page.Sources.Select(s => new { s.Source.ItemId, s.Source.Outlet, s.Source.Title, s.Source.Link, s.Source.Excerpt, s.Source.Published, s.Source.IsPost, s.IsNew, s.IsRead }),
            });
        });
        app.MapPost("/api/stories/{id}/explainer", async (string id, ReadingDesk desk, ExplainerDesk explainers, CancellationToken ct) =>
        {
            if (await desk.StoryAsync(id, ct) is null) return Results.NotFound();
            try { return Results.Ok(new { Explainer = await explainers.WriteAsync(id, ct) }); }
            catch (ClaudeFailedException e) { return Results.Json(new { error = e.Message }, statusCode: StatusCodes.Status503ServiceUnavailable); }
        });
        app.MapPost("/api/stories/{id}/open", async (string id, ReadingDesk desk, CancellationToken ct) =>
        {
            await desk.OpenedAsync(id, ct);
            return Results.NoContent();
        });
        app.MapPost("/api/items/{id}/open", async (string id, ReadingDesk desk, CancellationToken ct) => new { StoryId = await desk.OpenedItemAsync(id, ct) });
        app.MapPost("/api/stories/{id}/ask", AskAsync);

        app.MapGet("/api/saved", async (ReadingDesk desk, CancellationToken ct) =>
            new { Stories = (await desk.SavedAsync(ct)).Select(ViewOf) });
        app.MapGet("/api/read-stories", async (DateTimeOffset? before, ReadingDesk desk, CancellationToken ct) =>
        {
            var page = await desk.ReadStoriesAsync(before, ct);
            return new { Stories = page.Stories.Select(ViewOf), page.Next };
        });
        app.MapPut("/api/saved/{id}", async (string id, ReadingDesk desk, CancellationToken ct) => await desk.SaveAsync(id, ct) ? Results.NoContent() : Results.NotFound());
        app.MapDelete("/api/saved/{id}", async (string id, ReadingDesk desk, CancellationToken ct) =>
        {
            await desk.UnsaveAsync(id, ct);
            return Results.NoContent();
        });
        app.MapPost("/api/kept/{id}", async (string id, ReadingDesk desk, CancellationToken ct) => await desk.KeepAsync(id, ct) ? Results.NoContent() : Results.NotFound());
    }

    private static async Task AskAsync(string id, Question body, AskDesk desk, HttpContext context, CancellationToken ct)
    {
        Task Line(object line) => context.Response.WriteAsync(JsonSerializer.Serialize(line, JsonSerializerOptions.Web) + "\n", ct);
        context.Response.ContentType = "application/x-ndjson; charset=utf-8";
        try
        {
            await foreach (var text in desk.AskAsync(id, body.question ?? "", ct))
            {
                await Line(new { text });
                await context.Response.Body.FlushAsync(ct);
            }
            await Line(new { done = true });
        }
        catch (AskException e)
        {
            if (!context.Response.HasStarted) context.Response.StatusCode = e.Problem switch
            {
                AskProblem.NoStory => 404, AskProblem.Question => 400, AskProblem.DailyLimit => 429, _ => 503,
            };
            await Line(new { error = e.Message });
        }
    }

    private static object ViewOf(TileView view) => new
    {
        view.Tile.StoryId, view.Tile.Title, view.Tile.Subtitle, view.Tile.Topic, view.Tile.Posts, view.Tile.Developing, view.Tile.NeedsAction,
        view.Tile.Outlets, view.Tile.Image, view.Tile.Link, view.Tile.Newest, view.IsUpdated, view.IsRead,
    };

    private static object ViewOf(ListedStory view) => new
    {
        view.Story.Id, view.Story.Title, view.Story.Subtitle, view.Story.Topic, view.Story.Image, view.Story.Updated, view.IsRead,
        Posts = view.Story.Sources.Count, Outlets = view.Story.Sources.Select(s => s.Outlet).Distinct(),
    };

    private static string DateOf(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
