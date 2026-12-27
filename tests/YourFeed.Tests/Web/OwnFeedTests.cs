using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Editing;

namespace YourFeed.Tests.Web;

/// <summary>Everyone with access has a feed and keys of their own.</summary>
public sealed class OwnFeedTests : IDisposable
{
    private const string Admin = "admin@example.com", Friend = "friend@example.com", Key = "sk-ant-api03-friends-own-key-1234", Token = "AAAAAAAAAAAAAAAAAAAAfriends-x-token-5678";
    private readonly WebApp _app = new() { EnvironmentName = "Production" };

    public OwnFeedTests()
    {
        _app.Settings["Auth:Bypass"] = "false";
        _app.Settings["Auth:AdminEmail"] = Admin;
        _app.ClaudeKeys.NeedsKey = true;
        Send(Admin, HttpMethod.Post, "/api/access", new { email = Friend }).Wait();
    }

    public void Dispose() => _app.Dispose();

    private async Task<HttpResponseMessage> Send(string email, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        var principal = new { auth_typ = "google", claims = new[] { new { typ = "email", val = email }, new { typ = "email_verified", val = "true" } } };
        request.Headers.Add("X-MS-CLIENT-PRINCIPAL", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(principal))));
        request.Headers.Add("Origin", "http://localhost");
        if (body is not null) request.Content = JsonContent.Create(body);
        return await _app.CreateClient().SendAsync(request);
    }

    private async Task<JsonElement> Get(string email, string path) => await (await Send(email, HttpMethod.Get, path)).Content.ReadFromJsonAsync<JsonElement>();

    private async Task<HttpStatusCode> Save(string email, string service, string key) => (await Send(email, HttpMethod.Post, $"/api/keys/{service}", new { key })).StatusCode;

    private Task StoryOfFriend() => _app.StoreOf(Friend).TryCreateAsync(Documents.Story("s"), new Story("s", "Title", "Subtitle", "AI", false,
        [new StorySource("i", "c", "Example", "Original", "https://x.example/1", "Excerpt", _app.Clock.GetUtcNow(), _app.Clock.GetUtcNow(), false)]));

    [Fact]
    public async Task Sources_and_settings_of_one_person_are_not_those_of_another()
    {
        await Send(Friend, HttpMethod.Post, "/api/sources/channels", new { kind = "Feed", address = "https://friend.example/feed", title = "Friend's blog" });
        await Send(Friend, HttpMethod.Put, "/api/tuning/limit", new { value = 3 });

        Assert.Equal(1, (await Get(Friend, "/api/sources")).GetProperty("others").GetArrayLength());
        Assert.Equal(0, (await Get(Admin, "/api/sources")).GetProperty("others").GetArrayLength());
        Assert.Equal((3m, 20m), ((await Get(Friend, "/api/spending")).GetProperty("limit").GetDecimal(), (await Get(Admin, "/api/spending")).GetProperty("limit").GetDecimal()));
    }

    [Fact]
    public async Task Pictures_and_stories_of_one_person_are_not_served_to_another()
    {
        var picture = new string('a', 32);
        await _app.StoreOf(Friend).TryCreateBytesAsync(Documents.Image(picture), [1, 2, 3]);
        Assert.Equal(HttpStatusCode.OK, (await Send(Friend, HttpMethod.Get, $"/images/{picture}.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Admin, HttpMethod.Get, $"/images/{picture}.jpg")).StatusCode);
    }

    [Fact]
    public async Task A_key_is_saved_and_shown_only_by_its_end()
    {
        Assert.Equal(JsonValueKind.Null, (await Get(Friend, "/api/keys")).GetProperty("claude").ValueKind);
        Assert.Equal(HttpStatusCode.OK, await Save(Friend, "claude", $"  {Key}\n"));
        Assert.Equal(HttpStatusCode.OK, await Save(Friend, "x", Token));

        var text = await (await Send(Friend, HttpMethod.Get, "/api/keys")).Content.ReadAsStringAsync();
        Assert.Equal("""{"claude":{"ending":"1234"},"x":{"ending":"5678"}}""", text);
        Assert.Equal(JsonValueKind.Null, (await Get(Admin, "/api/keys")).GetProperty("claude").ValueKind);
    }

    [Fact]
    public async Task A_removed_key_is_gone()
    {
        await Save(Friend, "claude", Key);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(Friend, HttpMethod.Delete, "/api/keys/claude")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Get(Friend, "/api/keys")).GetProperty("claude").ValueKind);
    }

    [Theory]
    [InlineData("claude", "")]
    [InlineData("claude", "my key")]
    [InlineData("claude", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("claude", "sk-ant-short")]
    [InlineData("claude", "sk-ant-api03-with a space inside it")]
    [InlineData("x", "short")]
    [InlineData("x", "sk-ant-api03-friends-own-key-1234")]
    public async Task Something_that_cannot_be_that_key_is_refused_with_a_reason(string service, string typed)
    {
        var response = await Send(Friend, HttpMethod.Post, $"/api/keys/{service}", new { key = typed });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.NotEmpty((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!);
        Assert.Equal(JsonValueKind.Null, (await Get(Friend, "/api/keys")).GetProperty(service).ValueKind);
    }

    [Fact]
    public async Task A_key_that_Anthropic_refuses_is_not_saved_and_the_old_one_stays()
    {
        await Save(Friend, "claude", Key);
        _app.ClaudeKeys.Refused.Add("sk-ant-api03-this-one-was-revoked-9999");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Save(Friend, "claude", "sk-ant-api03-this-one-was-revoked-9999"));
        Assert.Equal("1234", (await Get(Friend, "/api/keys")).GetProperty("claude").GetProperty("ending").GetString());
    }

    [Fact]
    public async Task Everyone_is_led_through_the_setup_until_they_finish_it()
    {
        async Task<bool> IsSetUp(string email) => (await Get(email, "/api/me")).GetProperty("isSetUp").GetBoolean();
        Assert.False(await IsSetUp(Friend));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(Friend, HttpMethod.Post, "/api/me/setup")).StatusCode);
        Assert.Equal((true, false), (await IsSetUp(Friend), await IsSetUp(Admin)));
    }

    [Fact]
    public async Task Someone_who_already_has_an_edition_needs_no_setup()
    {
        var slot = _app.Clock.GetUtcNow();
        await _app.StoreOf(Admin).TryCreateAsync(Documents.Edition(slot), new Edition(slot, slot, [], []));
        Assert.True((await Get(Admin, "/api/me")).GetProperty("isSetUp").GetBoolean());
    }

    [Fact]
    public async Task There_are_no_keys_for_anything_else() => Assert.Equal(HttpStatusCode.NotFound, await Save(Friend, "other", Key));

    [Fact]
    public async Task Claude_is_asked_with_the_readers_own_key_and_counted_for_them()
    {
        await Save(Admin, "claude", "sk-ant-api03-administrators-key-0000");
        await Save(Friend, "claude", Key);
        await StoryOfFriend();
        _app.Claude.On(Step.Ask, _ => _app.Claude.Raw("Because of it."));

        var answer = await (await Send(Friend, HttpMethod.Post, "/api/stories/s/ask", new { question = "Why?" })).Content.ReadAsStringAsync();

        Assert.Contains("done", answer);
        Assert.Equal([Key], _app.ClaudeKeys.Opened);
        Assert.True((await Get(Friend, "/api/spending")).GetProperty("total").GetDecimal() > 0);
        Assert.Equal(0, (await Get(Admin, "/api/spending")).GetProperty("total").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Admin, HttpMethod.Post, "/api/stories/s/ask", new { question = "Why?" })).StatusCode);
    }

    [Fact]
    public async Task Someone_without_a_key_never_uses_anothers()
    {
        await Save(Admin, "claude", "sk-ant-api03-administrators-key-0000");
        await StoryOfFriend();

        var answer = await (await Send(Friend, HttpMethod.Post, "/api/stories/s/ask", new { question = "Why?" })).Content.ReadAsStringAsync();

        Assert.Contains("Settings", answer);
        Assert.Empty(_app.ClaudeKeys.Opened);
    }

    [Fact]
    public async Task Whether_X_can_be_read_depends_on_the_readers_own_token()
    {
        await Save(Friend, "x", Token);
        Assert.True((await Get(Friend, "/api/sources")).GetProperty("x").GetProperty("hasToken").GetBoolean());
        Assert.False((await Get(Admin, "/api/sources")).GetProperty("x").GetProperty("hasToken").GetBoolean());
    }

    [Fact]
    public async Task The_keys_of_a_removed_person_are_deleted_and_their_feed_waits_for_them()
    {
        await Save(Friend, "claude", Key);
        await Save(Friend, "x", Token);
        await Send(Friend, HttpMethod.Post, "/api/sources/channels", new { kind = "Feed", address = "https://friend.example/feed", title = "Friend's blog" });
        await Send(Admin, HttpMethod.Delete, "/api/access?email=" + Friend);
        await Send(Admin, HttpMethod.Post, "/api/access", new { email = Friend });

        Assert.Equal("""{"claude":null,"x":null}""", await (await Send(Friend, HttpMethod.Get, "/api/keys")).Content.ReadAsStringAsync());
        Assert.Equal(1, (await Get(Friend, "/api/sources")).GetProperty("others").GetArrayLength());
    }

    [Fact]
    public void On_the_laptop_the_administrator_must_be_set_so_that_it_is_clear_whose_feed_it_is()
    {
        using var app = new WebApp();
        app.Settings["Auth:AdminEmail"] = "";
        Assert.Contains("Auth:AdminEmail", Assert.Throws<InvalidOperationException>(() => app.CreateClient()).Message);
    }
}
