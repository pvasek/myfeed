using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace YourFeed.Tests.Web;

/// <summary>Who may use the app: one administrator from the settings, and the people the administrator approves.</summary>
public sealed class AccessTests : IDisposable
{
    private const string Admin = "admin@example.com", Friend = "friend@example.com";
    private readonly WebApp _app = new() { EnvironmentName = "Production" };

    public AccessTests()
    {
        _app.Settings["Auth:Bypass"] = "false";
        _app.Settings["Auth:AdminEmail"] = Admin;
    }

    public void Dispose() => _app.Dispose();

    private async Task<HttpResponseMessage> As(string email, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        var principal = new { auth_typ = "google", claims = new[] { new { typ = "email", val = email }, new { typ = "email_verified", val = "true" } } };
        request.Headers.Add("X-MS-CLIENT-PRINCIPAL", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(principal))));
        request.Headers.Add("Origin", "http://localhost");
        if (body is not null) request.Content = JsonContent.Create(body);
        return await _app.CreateClient().SendAsync(request);
    }

    private async Task<HttpStatusCode> Reads(string email) => (await As(email, HttpMethod.Get, "/api/status")).StatusCode;

    private Task<HttpResponseMessage> Approve(string email, string by = Admin) => As(by, HttpMethod.Post, "/api/access", new { email });

    private async Task<HttpStatusCode> Remove(string email, string by = Admin) =>
        (await As(by, HttpMethod.Delete, "/api/access?email=" + Uri.EscapeDataString(email))).StatusCode;

    private async Task<string[]> People() =>
        [.. (await (await As(Admin, HttpMethod.Get, "/api/access")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("people").EnumerateArray().Select(p => p.GetProperty("email").GetString()!)];

    [Fact]
    public async Task A_person_gets_in_once_the_administrator_approves_them()
    {
        Assert.Equal(HttpStatusCode.Forbidden, await Reads(Friend));
        Assert.Equal(HttpStatusCode.OK, (await Approve(Friend)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Reads(Friend));
        Assert.Equal(HttpStatusCode.OK, await Reads("Friend@Example.com"));
        Assert.Equal(HttpStatusCode.Forbidden, await Reads("stranger@example.com"));
    }

    [Fact]
    public async Task A_removed_person_is_refused_at_once()
    {
        await Approve(Friend);
        Assert.Equal(HttpStatusCode.NoContent, await Remove("FRIEND@example.com"));
        Assert.Equal(HttpStatusCode.Forbidden, await Reads(Friend));
        Assert.Equal(HttpStatusCode.NotFound, await Remove(Friend));
    }

    [Theory]
    [InlineData("name+tag@example.com")]
    [InlineData("one/two@example.com")]
    public async Task Unusual_addresses_can_be_approved_and_removed(string email)
    {
        await Approve(email);
        Assert.Equal(HttpStatusCode.OK, await Reads(email));
        Assert.Equal(HttpStatusCode.NoContent, await Remove(email));
        Assert.Empty(await People());
    }

    [Fact]
    public async Task The_list_shows_the_administrator_and_who_was_approved_when()
    {
        await Approve("  Zoe@Example.com ");
        await Approve(Friend);
        var list = await (await As(Admin, HttpMethod.Get, "/api/access")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(Admin, list.GetProperty("administrator").GetString());
        Assert.Equal([Friend, "zoe@example.com"], await People());
        Assert.Equal(_app.Clock.GetUtcNow(), list.GetProperty("people")[0].GetProperty("since").GetDateTimeOffset());
    }

    [Theory]
    [InlineData("")]
    [InlineData("friend")]
    [InlineData("friend@")]
    [InlineData("friend@example")]
    [InlineData("Friend <friend@example.com>")]
    [InlineData("a@example.com, b@example.com")]
    [InlineData("a@example.com b@example.com")]
    [InlineData("pete\u212A@example.com")]
    public async Task Something_that_is_no_single_address_is_refused_with_a_reason(string typed)
    {
        var response = await Approve(typed);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("address", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Empty(await People());
    }

    [Theory]
    [InlineData(Friend)]
    [InlineData("FRIEND@example.com")]
    [InlineData(Admin)]
    public async Task Someone_who_already_has_access_is_not_added_twice(string email)
    {
        await Approve(Friend);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Approve(email)).StatusCode);
        Assert.Equal([Friend], await People());
    }

    [Fact]
    public async Task Only_the_administrator_sees_and_changes_the_list()
    {
        await Approve(Friend);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Friend, HttpMethod.Get, "/api/access")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Approve("another@example.com", by: Friend)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await Remove(Friend, by: Friend));
        Assert.Equal([Friend], await People());
    }

    [Theory]
    [InlineData("ADMIN@example.com", true)]
    [InlineData(Friend, false)]
    public async Task Everyone_can_ask_who_they_are(string email, bool isAdministrator)
    {
        await Approve(Friend);
        var me = await (await As(email, HttpMethod.Get, "/api/me")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((email.ToLowerInvariant(), isAdministrator, true),
            (me.GetProperty("email").GetString(), me.GetProperty("isAdministrator").GetBoolean(), me.GetProperty("isSignedIn").GetBoolean()));
    }

    [Fact]
    public async Task On_the_laptop_the_reader_is_the_administrator_without_signing_in()
    {
        using var app = new WebApp();
        app.Settings["Auth:AdminEmail"] = Admin;
        var me = await app.CreateClient().GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal((Admin, true, false), (me.GetProperty("email").GetString(), me.GetProperty("isAdministrator").GetBoolean(), me.GetProperty("isSignedIn").GetBoolean()));
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/api/access")).StatusCode);
    }

    [Theory]
    [InlineData(Admin)]
    [InlineData(Friend)]
    public async Task The_browser_asks_again_every_time_so_it_never_shows_a_removed_person_a_kept_copy(string email) =>
        Assert.True((await As(email, HttpMethod.Get, "/api/status")).Headers.CacheControl?.NoCache);

    [Fact]
    public async Task A_new_administrator_in_the_settings_replaces_the_old_one()
    {
        _app.Settings["Auth:AdminEmail"] = "new@example.com";
        Assert.Equal(HttpStatusCode.OK, await Reads("new@example.com"));
        Assert.Equal(HttpStatusCode.Forbidden, await Reads(Admin));
    }

    [Fact]
    public async Task A_refused_person_sees_which_account_they_used()
    {
        var page = await (await As("a&b@example.com", HttpMethod.Get, "/")).Content.ReadAsStringAsync();
        Assert.Contains("a&amp;b@example.com", page);
        Assert.DoesNotContain(Admin, page);
    }
}
