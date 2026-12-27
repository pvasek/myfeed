using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using YourFeed.Core.Access;

namespace YourFeed.Web;

/// <summary>Who a request comes from.</summary>
/// <param name="IsSignedIn">False on the laptop when sign-in is skipped.</param>
public sealed record Visitor(string Email, bool IsAdministrator, bool IsSignedIn)
{
    public string UserId { get; } = User.IdOf(Email);

    public static Visitor Of(HttpContext context) => context.Features.GetRequiredFeature<Visitor>();
}

/// <summary>
/// Only the administrator and approved people get in. Container Apps, or <see cref="LocalSignIn"/> on the laptop, signs people in
/// before requests get here.
/// </summary>
public sealed class SignIn(RequestDelegate next, AccessDesk access)
{
    /// <summary>Adds sign-in, or the laptop bypass where that is safe.</summary>
    public static void Use(WebApplication app)
    {
        var (isBypassed, isLocal) = (app.Configuration.GetValue<bool>("Auth:Bypass"), LocalSignIn.IsOn(app.Configuration));
        if ((isBypassed || isLocal) && (!app.Environment.IsDevelopment() || !string.IsNullOrEmpty(app.Configuration["CONTAINER_APP_NAME"])))
            throw new InvalidOperationException("Auth:Bypass and Auth:LocalGoogle are only for development on the laptop.");
        if (isLocal) LocalSignIn.Use(app);
        if (isLocal || !isBypassed)
        {
            app.UseMiddleware<SignIn>();
            return;
        }
        var administrator = app.Services.GetRequiredService<AccessDesk>().Administrator
            ?? throw new InvalidOperationException("Set Auth:AdminEmail to one address. On the laptop, the administrator's feed is shown.");
        var owner = new Visitor(administrator, IsAdministrator: true, IsSignedIn: false);
        app.Use((context, next) =>
        {
            context.Features.Set(owner);
            return next(context);
        });
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var email = VerifiedEmail(context.Request.Headers["X-MS-CLIENT-PRINCIPAL"]);
        if (await access.MayEnterAsync(email, context.RequestAborted))
        {
            context.Features.Set(new Visitor(email!.ToLowerInvariant(), access.IsAdministrator(email), IsSignedIn: true));
            await next(context);
            return;
        }
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "text/html; charset=utf-8";
        var account = email is null ? "" : $"<p>You signed in as <b>{HtmlEncoder.Default.Encode(email)}</b>.</p>";
        await context.Response.WriteAsync($"""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Your feed</title>
            <h1>This account is not allowed</h1>
            {account}
            <p>Your feed is private. Ask its administrator for access, or <a href="/.auth/logout">sign out</a> and use another account.</p></html>
            """);
    }

    private static string? VerifiedEmail(string? header)
    {
        if (string.IsNullOrEmpty(header)) return null;
        Principal? principal;
        try
        {
            principal = JsonSerializer.Deserialize<Principal>(Convert.FromBase64String(header), JsonSerializerOptions.Web);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
        if (principal?.Claims is null || principal.Provider != "google") return null;

        string? Only(params string[] types)
        {
            var values = principal.Claims.Where(c => types.Contains(c.Typ)).Select(c => c.Val).Distinct().ToList();
            return values.Count == 1 ? values[0] : null;
        }
        var verified = string.Equals(Only("email_verified"), "true", StringComparison.OrdinalIgnoreCase);
        return verified ? Only("email", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress") : null;
    }

    private sealed record Principal([property: JsonPropertyName("auth_typ")] string? Provider, List<Claim>? Claims);

    private sealed record Claim(string? Typ, string? Val);
}
