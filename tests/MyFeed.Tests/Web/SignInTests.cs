using System.Net;
using System.Text;
using System.Text.Json;

namespace MyFeed.Tests.Web;

public sealed class SignInTests : IDisposable
{
    private readonly WebApp _app = new() { EnvironmentName = "Production" };

    public SignInTests()
    {
        _app.Settings["Auth:Bypass"] = "false";
        _app.Settings["Auth:AdminEmail"] = "reader@example.com";
    }

    [Theory]
    [InlineData("reader@example.com")]
    [InlineData("READER@Example.com")]
    public async Task The_administrator_gets_in(string email) =>
        Assert.Equal(HttpStatusCode.OK, await StatusFor(Identity(email)));

    [Fact]
    public async Task Any_other_address_is_refused() =>
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(Identity("stranger@example.com")));

    private async Task<HttpStatusCode> StatusFor(string? identity)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/status");
        if (identity is not null) request.Headers.Add("X-MS-CLIENT-PRINCIPAL", identity);
        return (await _app.CreateClient().SendAsync(request)).StatusCode;
    }

    private static string Identity(string email, string verified = "true", string provider = "google") =>
        Encode(new { auth_typ = provider, claims = new[] { new { typ = "email", val = email }, new { typ = "email_verified", val = verified } } });

    private static string Encode(object principal) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(principal)));

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task A_missing_identity_is_refused() =>
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(null));

    [Theory]
    [InlineData("not base64 !!!")]
    [InlineData("bm90IGpzb24=")]
    [InlineData("bnVsbA==")]
    [InlineData("e30=")]
    public async Task A_malformed_identity_is_refused(string header) =>
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(header));

    [Fact]
    public async Task An_unverified_address_is_refused() =>
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(Identity("reader@example.com", verified: "false")));

    [Fact]
    public async Task An_address_without_a_verified_claim_is_refused() =>
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(Encode(
            new { auth_typ = "google", claims = new[] { new { typ = "email", val = "reader@example.com" } } })));

    [Fact]
    public async Task An_identity_from_another_provider_is_refused() =>
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(Identity("reader@example.com", provider: "github")));

    [Fact]
    public async Task Two_different_addresses_in_one_identity_are_refused() =>
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(Encode(new
        {
            auth_typ = "google",
            claims = new[]
            {
                new { typ = "email", val = "reader@example.com" }, new { typ = "email", val = "stranger@example.com" },
                new { typ = "email_verified", val = "true" },
            },
        })));

    [Theory]
    [InlineData("")]
    [InlineData(" , ,")]
    [InlineData("reader@example.com, second@example.com")]
    public async Task A_missing_or_unclear_administrator_refuses_everyone(string administrator)
    {
        _app.Settings["Auth:AdminEmail"] = administrator;
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(Identity("reader@example.com")));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusFor(Identity("")));
    }

    [Fact]
    public async Task A_refused_visitor_sees_a_page_that_says_so_and_can_sign_out()
    {
        var response = await _app.CreateClient().GetAsync("/");
        var page = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("not allowed", page);
        Assert.Contains("/.auth/logout", page);
    }

    [Fact]
    public void The_bypass_cannot_run_outside_development()
    {
        _app.Settings["Auth:Bypass"] = "true";
        Assert.Throws<InvalidOperationException>(() => _app.CreateClient());
    }

    [Fact]
    public void The_bypass_cannot_run_in_Azure_even_in_development()
    {
        using var app = new WebApp();
        app.Settings["CONTAINER_APP_NAME"] = "myfeed";
        Assert.Throws<InvalidOperationException>(() => app.CreateClient());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("https://evil.example", "cross-site")]
    [InlineData("https://evil.example", null)]
    [InlineData(null, "cross-site")]
    [InlineData("http://localhost", "same-site")]
    [InlineData("null", null)]
    public async Task A_change_from_anywhere_else_is_refused(string? origin, string? site) =>
        Assert.Equal(HttpStatusCode.Forbidden, await Change(origin, site));

    [Theory]
    [InlineData("http://localhost", "same-origin")]
    [InlineData("http://localhost", null)]
    public async Task A_change_from_the_app_itself_is_let_through(string? origin, string? site) =>
        Assert.NotEqual(HttpStatusCode.Forbidden, await Change(origin, site));

    [Theory]
    [InlineData("https://myfeed.example", "same-origin", true)]
    [InlineData("https://evil.example", "cross-site", false)]
    [InlineData("https://other.example", "same-site", false)]
    [InlineData("https://myfeed.example", null, false)]
    public async Task Behind_a_proxy_that_sends_its_own_host_the_browser_decides(string origin, string? site, bool isLetThrough) =>
        Assert.Equal(isLetThrough, await Change(origin, site, host: "127.0.0.1:8080") != HttpStatusCode.Forbidden);

    [Fact]
    public async Task Pages_carry_a_strict_content_security_policy()
    {
        using var app = new WebApp();
        var response = await app.CreateClient().GetAsync("/api/status");

        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains("script-src 'self'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.DoesNotContain("unsafe", policy);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("same-origin", response.Headers.GetValues("Referrer-Policy").Single());
    }

    private async Task<HttpStatusCode> Change(string? origin, string? site, string? host = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/anything");
        request.Headers.Add("X-MS-CLIENT-PRINCIPAL", Identity("reader@example.com"));
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (host is not null) request.Headers.Host = host;
        if (site is not null) request.Headers.Add("Sec-Fetch-Site", site);
        return (await _app.CreateClient().SendAsync(request)).StatusCode;
    }
}
