using YourFeed.Core.Access;

namespace YourFeed.Web;

/// <summary>Who is signed in, and the administrator's list of approved people.</summary>
public static class AccessApi
{
    public sealed record Person(string? email);

    public static void MapAccess(this WebApplication app)
    {
        app.MapGet("/api/me", async (Visitor visitor, SetupDesk setup, CancellationToken ct) =>
            new { visitor.Email, visitor.IsAdministrator, visitor.IsSignedIn, IsSetUp = await setup.IsDoneAsync(ct) });
        app.MapPost("/api/me/setup", async (SetupDesk setup, CancellationToken ct) =>
        {
            await setup.FinishAsync(ct);
            return Results.NoContent();
        });

        var list = app.MapGroup("/api/access").AddEndpointFilter(async (call, next) =>
            Visitor.Of(call.HttpContext).IsAdministrator ? await next(call) : Results.StatusCode(StatusCodes.Status403Forbidden));
        list.MapGet("", async (AccessDesk desk, CancellationToken ct) => new { desk.Administrator, People = await desk.ApprovedAsync(ct) });
        list.MapPost("", async (Person body, AccessDesk desk, CancellationToken ct) => await desk.ApproveAsync(body.email ?? "", ct) switch
        {
            Approval.Added => Results.Ok(new { Added = true }),
            Approval.HadAccess => Refusal("This address already has access."),
            _ => Refusal("That is not one email address."),
        });
        // Not a part of the path, where a slash in an address would get lost.
        list.MapDelete("", async (string email, AccessDesk desk, CancellationToken ct) => await desk.RemoveAsync(email, ct) ? Results.NoContent() : Results.NotFound());
    }

    private static IResult Refusal(string error) => Results.Json(new { error }, statusCode: StatusCodes.Status422UnprocessableEntity);
}
