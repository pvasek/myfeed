using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace YourFeed.Tests.Web;

/// <summary>Signing in with Google on the laptop, with a stand-in for Google.</summary>
public sealed class LocalSignInTests : IDisposable
{
    private readonly FakeGoogle _google = new();
    private readonly WebApp _app;

    public LocalSignInTests()
    {
        _app = new WebApp { MoreServices = s => s.Configure<OpenIdConnectOptions>("google", o => o.BackchannelHttpHandler = _google) };
        _app.Settings["Auth:Bypass"] = "false";
        _app.Settings["Auth:LocalGoogle"] = "true";
        _app.Settings["Deploy:GOOGLE_CLIENT_ID"] = FakeGoogle.ClientId;
        _app.Settings["Deploy:GOOGLE_CLIENT_SECRET"] = "secret";
        _app.Clock.SetUtcNow(DateTimeOffset.UtcNow); // cookies and tokens go by the real time
    }

    private HttpClient Browser() => _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>Opens a page, chooses an account at Google, and returns where the app leads afterwards.</summary>
    private async Task<string> SignIn(HttpClient browser, string email, bool isVerified = true, string path = "/")
    {
        var asked = HttpUtility.ParseQueryString((await browser.GetAsync(path)).Headers.Location!.Query);
        _google.Choose(email, isVerified, asked["nonce"]!);
        var back = await browser.GetAsync($"/.auth/login/google/callback?code=code&state={Uri.EscapeDataString(asked["state"]!)}");
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        return back.Headers.Location!.OriginalString;
    }

    [Fact]
    public async Task Someone_who_is_not_signed_in_is_sent_to_google()
    {
        var response = await Browser().GetAsync("/sources");
        Assert.Equal((HttpStatusCode.Redirect, "accounts.google.com"), (response.StatusCode, response.Headers.Location!.Host));
        var asked = HttpUtility.ParseQueryString(response.Headers.Location.Query);
        Assert.Equal((FakeGoogle.ClientId, "http://localhost/.auth/login/google/callback", "openid email", "code"), (asked["client_id"], asked["redirect_uri"], asked["scope"], asked["response_type"]));
    }

    [Fact]
    public async Task The_administrator_gets_to_the_page_they_wanted()
    {
        var browser = Browser();
        Assert.Equal("/sources?a=b", await SignIn(browser, "Owner@example.com", path: "/sources?a=b"));
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(("owner@example.com", true, true), (me.GetProperty("email").GetString(), me.GetProperty("isAdministrator").GetBoolean(), me.GetProperty("isSignedIn").GetBoolean()));
    }

    [Fact]
    public async Task Someone_else_gets_in_only_once_they_are_approved()
    {
        var (owner, friend) = (Browser(), Browser());
        await SignIn(friend, "friend@example.com");
        var refused = await friend.GetAsync("/");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("friend@example.com", await refused.Content.ReadAsStringAsync());

        await SignIn(owner, "owner@example.com");
        var approval = new HttpRequestMessage(HttpMethod.Post, "/api/access") { Content = JsonContent.Create(new { email = "friend@example.com" }) };
        approval.Headers.Add("Origin", "http://localhost");
        Assert.True((await owner.SendAsync(approval)).IsSuccessStatusCode);
        var me = await friend.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(("friend@example.com", false), (me.GetProperty("email").GetString(), me.GetProperty("isAdministrator").GetBoolean()));
    }

    [Fact]
    public async Task An_address_google_has_not_verified_is_refused()
    {
        var browser = Browser();
        await SignIn(browser, "owner@example.com", isVerified: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Nobody_can_say_themselves_who_they_are()
    {
        var forged = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"auth_typ":"google","claims":[{"typ":"email","val":"owner@example.com"},{"typ":"email_verified","val":"true"}]}"""));
        var (stranger, friend) = (Browser(), Browser());
        await SignIn(friend, "friend@example.com");
        foreach (var browser in new[] { stranger, friend }) browser.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL", forged);
        Assert.Equal(HttpStatusCode.Redirect, (await stranger.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_it()
    {
        var browser = Browser();
        await SignIn(browser, "owner@example.com");
        Assert.Equal("/.auth/logout/complete", (await browser.GetAsync("/.auth/logout")).Headers.Location!.OriginalString);
        Assert.Contains("signed out", await browser.GetStringAsync("/.auth/logout/complete"));
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task An_answer_that_was_not_asked_for_is_refused_with_a_page()
    {
        var browser = Browser();
        var page = await browser.GetAsync("/.auth/login/google/callback?code=code&state=made-up");
        Assert.Contains("did not work", await page.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/api/me")).StatusCode);
    }

    [Theory]
    [InlineData("Deploy:GOOGLE_CLIENT_ID", "")]
    [InlineData("Deploy:GOOGLE_CLIENT_SECRET", "")]
    [InlineData("Deploy:GOOGLE_CLIENT_SECRET", "{\"web\":{}}")]
    [InlineData("CONTAINER_APP_NAME", "yourfeed")]
    public void It_does_not_start_without_its_settings_or_in_azure(string setting, string value)
    {
        _app.Settings[setting] = value;
        Assert.Throws<InvalidOperationException>(() => _app.CreateClient());
    }

    [Fact]
    public void It_does_not_start_outside_development()
    {
        using var app = new WebApp { EnvironmentName = "Production" };
        (app.Settings["Auth:Bypass"], app.Settings["Auth:LocalGoogle"]) = ("false", "true");
        Assert.Throws<InvalidOperationException>(() => app.CreateClient());
    }

    public void Dispose() => _app.Dispose();

    /// <summary>The three addresses of Google that the app itself asks.</summary>
    private sealed class FakeGoogle : HttpMessageHandler
    {
        public const string ClientId = "client.apps.googleusercontent.com";
        private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "key" };
        private string _token = "";

        public void Choose(string email, bool isVerified, string nonce) => _token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://accounts.google.com", Audience = ClientId, Expires = DateTime.UtcNow.AddHours(1), SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object> { ["sub"] = "1", ["email"] = email, ["email_verified"] = isVerified, ["nonce"] = nonce },
        });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var p = _key.Rsa.ExportParameters(false);
            object? answer = request.RequestUri!.AbsoluteUri switch
            {
                "https://accounts.google.com/.well-known/openid-configuration" => new
                {
                    issuer = "https://accounts.google.com", authorization_endpoint = "https://accounts.google.com/o/oauth2/v2/auth", token_endpoint = "https://oauth2.googleapis.com/token",
                    jwks_uri = "https://www.googleapis.com/oauth2/v3/certs",
                },
                "https://www.googleapis.com/oauth2/v3/certs" => new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = "key", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } },
                "https://oauth2.googleapis.com/token" => new { access_token = "a", token_type = "Bearer", expires_in = 3600, id_token = _token },
                _ => null,
            };
            return Task.FromResult(new HttpResponseMessage(answer is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = JsonContent.Create(answer) });
        }
    }
}
