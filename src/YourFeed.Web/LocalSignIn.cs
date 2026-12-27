using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace YourFeed.Web;

/// <summary>
/// Signs people in with Google on the laptop the way Container Apps does it in Azure: before a request reaches the app, at the
/// same addresses, and with the same header that says who it is. So the app's own check can be tried without deploying it.
/// </summary>
public static class LocalSignIn
{
    private const string Google = "google", Principal = "X-MS-CLIENT-PRINCIPAL";
    private const string ClientId = "Deploy:GOOGLE_CLIENT_ID", ClientSecret = "Deploy:GOOGLE_CLIENT_SECRET";

    public static bool IsOn(IConfiguration configuration) => configuration.GetValue<bool>("Auth:LocalGoogle");

    public static void AddLocalSignIn(this IServiceCollection services)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie().AddOpenIdConnect(Google, _ => { });
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme).Configure(o =>
        {
            o.Cookie.Name = "yourfeed-local";
            o.ExpireTimeSpan = TimeSpan.FromDays(30);
            o.SlidingExpiration = false;
        });
        services.AddOptions<OpenIdConnectOptions>(Google).Configure<IConfiguration>((o, configuration) =>
        {
            o.Authority = "https://accounts.google.com";
            o.ClientId = configuration[ClientId];
            o.ClientSecret = configuration[ClientSecret];
            o.CallbackPath = "/.auth/login/google/callback";
            o.ResponseType = "code";
            o.ResponseMode = "query";
            o.Scope.Clear();
            o.Scope.Add("openid");
            o.Scope.Add("email");
            o.Prompt = "select_account"; // so that several accounts can be tried
            o.MapInboundClaims = false;
            // Without https, a browser keeps these only when they don't ask for it.
            foreach (var cookie in new[] { o.CorrelationCookie, o.NonceCookie }) (cookie.SameSite, cookie.SecurePolicy) = (SameSiteMode.Lax, CookieSecurePolicy.SameAsRequest);
            o.Events.OnRemoteFailure = async context =>
            {
                context.HandleResponse();
                await PageAsync(context.Response, "Signing in did not work", $"<p>{HtmlEncoder.Default.Encode(context.Failure?.Message ?? "")}</p><p><a href=\"/\">Try again</a></p>");
            };
        });
    }

    public static void Use(WebApplication app)
    {
        foreach (var name in new[] { ClientId, ClientSecret })
            if (string.IsNullOrWhiteSpace(app.Configuration[name])) throw new InvalidOperationException($"Signing in with Google on the laptop needs the user secret {name}.");
        if (app.Configuration[ClientSecret]!.TrimStart().StartsWith('{'))
            throw new InvalidOperationException($"{ClientSecret} holds Google's whole file. Only its client_secret belongs there.");

        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            context.Request.Headers.Remove(Principal); // only this place may say who it is
            var path = context.Request.Path;
            if (path == "/.auth/logout")
            {
                await context.SignOutAsync();
                context.Response.Redirect("/.auth/logout/complete");
            }
            else if (path == "/.auth/logout/complete") await PageAsync(context.Response, "You are signed out", "<p><a href=\"/\">Sign in again</a></p>");
            else if (context.User.Identity?.IsAuthenticated != true || path.StartsWithSegments("/.auth"))
                await context.ChallengeAsync(Google, new AuthenticationProperties { RedirectUri = path.StartsWithSegments("/.auth") ? "/" : path + context.Request.QueryString });
            else
            {
                context.Request.Headers[Principal] = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                    new { auth_typ = Google, claims = context.User.Claims.Select(c => new { typ = c.Type, val = c.Value }) }));
                await next();
            }
        });
    }

    private static Task PageAsync(HttpResponse response, string title, string text)
    {
        response.ContentType = "text/html; charset=utf-8";
        return response.WriteAsync($"""<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Your feed</title><h1>{title}</h1>{text}</html>""");
    }
}
