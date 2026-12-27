using YourFeed.Core.Access;

namespace YourFeed.Web;

/// <summary>The reader's own keys. They can be set and removed, but only their ends are ever sent back.</summary>
public static class KeysApi
{
    public sealed record Typed(string? key);

    public static void MapKeys(this WebApplication app)
    {
        app.MapGet("/api/keys", async (KeysDesk desk, CancellationToken ct) =>
            new { Claude = await desk.FindAsync(Service.Claude, ct), X = await desk.FindAsync(Service.X, ct) });
        app.MapPost("/api/keys/{service}", async (string service, Typed body, KeysDesk desk, CancellationToken ct) =>
            ServiceOf(service) is not { } s ? Results.NotFound()
            : await desk.SaveAsync(s, body.key ?? "", ct) is { } error ? Results.Json(new { error }, statusCode: StatusCodes.Status422UnprocessableEntity)
            : Results.Ok(new { Saved = true }));
        app.MapDelete("/api/keys/{service}", async (string service, KeysDesk desk, CancellationToken ct) =>
        {
            if (ServiceOf(service) is not { } s) return Results.NotFound();
            await desk.RemoveAsync(s, ct);
            return Results.NoContent();
        });
    }

    private static Service? ServiceOf(string name) => name switch { "claude" => Service.Claude, "x" => Service.X, _ => null };
}
