using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Sources;
using YourFeed.Storage;
using YourFeed.Tests.Collecting;

namespace YourFeed.Tests.Web;

/// <summary>The Sources page over HTTP.</summary>
public sealed class SourcesApiTests : IDisposable
{
    private readonly WebApp _app = new();
    private const string Feed = "https://example.com/feed.xml";

    private HttpClient Client()
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");
        return client;
    }

    private async Task<JsonElement> Page() => await Client().GetFromJsonAsync<JsonElement>("/api/sources");

    private async Task<(HttpStatusCode Status, JsonElement? Body)> Send(string method, string path, object? body = null)
    {
        var response = await Client().SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(body ?? new { }) });
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text == "" ? null : JsonDocument.Parse(text).RootElement);
    }

    private async Task<string> AddedFeed()
    {
        await Send("POST", "/api/sources/channels", new { kind = "Feed", address = Feed, title = "The blog" });
        return (await Page()).GetProperty("others")[0].GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task A_feed_is_previewed_added_and_listed()
    {
        _app.Web.Serve(Feed, Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));
        var (status, body) = await Send("POST", "/api/sources/preview", new { kind = "Feed", address = Feed });
        Assert.Equal((HttpStatusCode.OK, "First"), (status, body!.Value.GetProperty("feeds")[0].GetProperty("latest")[0].GetProperty("title").GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await Send("POST", "/api/sources/channels", new { kind = "Feed", address = Feed, title = "The blog" })).Status);
        var channel = (await Page()).GetProperty("others")[0];
        Assert.Equal(("The blog", "Feed", "Active"), (channel.GetProperty("title").GetString(), channel.GetProperty("kind").GetString(), channel.GetProperty("state").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, (await Send("POST", "/api/sources/channels", new { kind = "Feed", address = Feed, title = "x" })).Status);
    }

    [Fact]
    public async Task A_site_without_a_feed_is_previewed_with_the_links_that_count_as_posts()
    {
        _app.Web.Serve("https://example.com/news", "<main>" + string.Concat(Enumerable.Range(1, 4).Select(i => $"<a href='/news/{i}'>The title of post number {i}</a>")) + "</main>", "text/html");
        var (_, body) = await Send("POST", "/api/sources/preview", new { kind = "Site", address = "example.com/news" });
        var feed = body!.Value.GetProperty("feeds")[0];
        Assert.Equal((4, "https://example.com/news"), (feed.GetProperty("latest").GetArrayLength(), feed.GetProperty("address").GetString()));
    }

    [Theory]
    [InlineData("Feed", "nonsense")]
    [InlineData("Site", "nonsense")]
    [InlineData("Bluesky", "nonsense")]
    [InlineData("Mastodon", "nonsense")]
    public async Task A_preview_that_fails_gives_the_reason(string kind, string address)
    {
        var (status, body) = await Send("POST", "/api/sources/preview", new { kind, address });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.NotEqual("", body!.Value.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("Nitter")]
    [InlineData("Digest")]
    [InlineData("nonsense")]
    public async Task Only_kinds_that_can_be_added_are_accepted(string kind)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("POST", "/api/sources/channels", new { kind, address = Feed, title = "x" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("POST", "/api/sources/preview", new { kind, address = Feed })).Status);
    }

    [Fact]
    public async Task A_source_is_renamed_marked_as_a_digest_and_removed()
    {
        var id = await AddedFeed();
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/channels/" + id, new { title = "New name" })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/channels/" + id, new { isDigest = true })).Status);
        var channel = (await Page()).GetProperty("others")[0];
        Assert.Equal(("New name", true), (channel.GetProperty("title").GetString(), channel.GetProperty("isDigest").GetBoolean()));

        Assert.Equal(HttpStatusCode.NoContent, (await Send("DELETE", "/api/sources/channels/" + id)).Status);
        Assert.Equal(0, (await Page()).GetProperty("others").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await Send("DELETE", "/api/sources/channels/nothing")).Status);
    }

    [Fact]
    public async Task People_are_listed_with_their_channels_and_how_many_are_covered()
    {
        await _app.Store.TryCreateAsync(Documents.People, new PeopleList([new Person("p1", "One", "one"), new Person("p2", "Two", "two")]));
        await _app.Store.TryCreateAsync(Documents.Channels, new ChannelList([new Channel("c", ChannelKind.Bluesky, "https://bsky.app/profile/one.example", "One · Bluesky") { PersonId = "p1", IsMirror = true }]));
        var page = await Page();
        Assert.Equal((1, 1), (page.GetProperty("covered").GetInt32(), page.GetProperty("notCovered").GetInt32()));
        var one = page.GetProperty("people")[0];
        Assert.Equal(("One", true, true), (one.GetProperty("name").GetString(), one.GetProperty("isCovered").GetBoolean(), one.GetProperty("channels")[0].GetProperty("isMirror").GetBoolean()));
    }

    [Fact]
    public async Task A_channel_can_be_added_to_a_person_by_hand()
    {
        await _app.Store.TryCreateAsync(Documents.People, new PeopleList([new Person("p1", "One", "one")]));
        await Send("POST", "/api/sources/channels", new { kind = "Feed", address = Feed, title = "Their blog", personId = "p1" });
        Assert.Equal("Their blog", (await Page()).GetProperty("people")[0].GetProperty("channels")[0].GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("POST", "/api/sources/channels", new { kind = "Feed", address = Feed + "2", title = "x", personId = "nobody" })).Status);
    }

    [Fact]
    public async Task One_handle_is_looked_up_at_once_and_its_suggestion_confirmed()
    {
        _app.Claude.On(Step.Resolve, _ => (object)new { name = "", sites = new[] { "https://one.example/" } });
        _app.Web.Serve("https://one.example/", "<link rel=alternate type='application/rss+xml' href='/feed.xml'><a href='https://x.com/one'>x</a>", "text/html")
            .Serve("https://one.example/feed.xml", Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));
        _app.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero));

        var (_, body) = await Send("POST", "/api/sources/people", new { text = "@one" });
        Assert.Equal((1, 0), (body!.Value.GetProperty("added").GetInt32(), body.Value.GetProperty("queued").GetInt32()));

        var suggestion = (await Page()).GetProperty("suggestions")[0];
        Assert.True(suggestion.GetProperty("isStrong").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await Send("POST", $"/api/sources/suggestions/{suggestion.GetProperty("id").GetString()}/confirm")).Status);
        Assert.True((await Page()).GetProperty("people")[0].GetProperty("isCovered").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Send("POST", "/api/sources/suggestions/nothing/reject")).Status);
    }

    [Fact]
    public async Task Several_handles_wait_in_the_queue()
    {
        var (_, body) = await Send("POST", "/api/sources/people", new { text = "one two three" });
        Assert.Equal((3, 3), (body!.Value.GetProperty("added").GetInt32(), body.Value.GetProperty("queued").GetInt32()));
        Assert.Equal(3, (await Page()).GetProperty("queued").GetInt32());
        Assert.Empty(_app.Web.Requests);
    }

    [Fact]
    public async Task Looking_for_someone_again_is_possible()
    {
        await Send("POST", "/api/sources/people", new { text = "one two" });
        await Send("POST", $"/api/sources/people/{Person.IdFor("one")}/resolve", new { site = "nowhere.example" });
        Assert.Contains(_app.Web.Requests, r => r.Address.Host == "nowhere.example");
        Assert.Equal(HttpStatusCode.NotFound, (await Send("POST", "/api/sources/people/nobody/resolve", new { })).Status);
    }

    [Fact]
    public async Task Nitter_is_off_and_can_be_switched()
    {
        Assert.False((await Page()).GetProperty("nitter").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/nitter", new { on = true })).Status);
        Assert.True((await Page()).GetProperty("nitter").GetBoolean());
    }

    [Fact]
    public async Task The_people_on_x_and_what_they_may_cost_are_settings()
    {
        var x = (await Page()).GetProperty("x");
        Assert.Equal((0, false), (x.GetProperty("handles").GetArrayLength(), x.GetProperty("hasToken").GetBoolean()));

        var (_, answer) = await Send("POST", "/api/sources/x", new { text = "@one two what?" });
        Assert.Equal("what?", answer!.Value.GetProperty("ignored")[0].GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/x/limit", new { value = 7.5 })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/x/per-day", new { value = 8 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("PUT", "/api/sources/x/limit", new { value = -1 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("PUT", "/api/sources/x/per-day", new { value = 4 })).Status);

        var page = await Page();
        x = page.GetProperty("x");
        Assert.Equal((2, 7.5m, 8), (x.GetProperty("handles").GetArrayLength(), x.GetProperty("monthlyLimit").GetDecimal(), x.GetProperty("perDay").GetInt32()));
        Assert.Equal((2, 0), (page.GetProperty("people").GetArrayLength(), page.GetProperty("queued").GetInt32()));
    }

    [Fact]
    public async Task The_page_tells_that_there_is_a_token_but_never_shows_it()
    {
        _app.Settings["X:BearerToken"] = "very-secret";
        var text = await Client().GetStringAsync("/api/sources");
        Assert.Contains("\"hasToken\":true", text);
        Assert.DoesNotContain("very-secret", text);
    }

    [Theory]
    [InlineData("POST", "/api/sources/x")]
    [InlineData("PUT", "/api/sources/x/limit")]
    [InlineData("POST", "/api/sources/preview")]
    [InlineData("POST", "/api/sources/channels")]
    [InlineData("PUT", "/api/sources/channels/x")]
    [InlineData("DELETE", "/api/sources/channels/x")]
    [InlineData("POST", "/api/sources/people")]
    [InlineData("PUT", "/api/sources/nitter")]
    public async Task Every_change_needs_the_apps_own_origin(string method, string path) =>
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) })).StatusCode);

    public void Dispose() => _app.Dispose();
}
