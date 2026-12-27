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

    private async Task<JsonElement> Add(string text)
    {
        var (status, body) = await Send("POST", "/api/sources/add", new { text });
        Assert.Equal(HttpStatusCode.OK, status);
        return body!.Value;
    }

    private static string? Text(JsonElement e, string name) => e.GetProperty(name).GetString();

    [Fact]
    public async Task A_feed_is_recognised_followed_and_listed()
    {
        _app.Web.Serve(Feed, Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));
        var added = await Add(Feed);
        Assert.Equal(("Feed", false, "First"), (Text(added, "kind"), added.GetProperty("found")[0].GetProperty("isFollowed").GetBoolean(), Text(added.GetProperty("found")[0].GetProperty("latest")[0], "title")));
        var channel = (await Page()).GetProperty("others")[0];
        Assert.Equal(("Example", "Feed", "Active"), (Text(channel, "title"), Text(channel, "kind"), Text(channel, "state")));

        Assert.True((await Add(Feed)).GetProperty("found")[0].GetProperty("isFollowed").GetBoolean());
        Assert.Equal(1, (await Page()).GetProperty("others").GetArrayLength());
    }

    [Fact]
    public async Task Of_several_feeds_the_reader_chooses_and_doubles_and_comments_are_left_out()
    {
        _app.Web.Serve("https://example.com/", string.Concat(new[] { "/rss.xml", "/atom.xml", "/news.xml", "/comments/feed" }.Select(p => $"<link rel=alternate type='application/rss+xml' href='{p}'>")), "text/html");
        foreach (var same in new[] { "rss.xml", "atom.xml" }) _app.Web.Serve("https://example.com/" + same, Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));
        foreach (var other in new[] { "news.xml", "comments/feed" }) _app.Web.Serve("https://example.com/" + other, Feeds.Rss(("2", "Other " + other, "Fri, 27 Nov 2026 10:00:00 GMT")));

        Assert.Equal(["https://example.com/rss.xml", "https://example.com/news.xml"], (await Add("example.com")).GetProperty("found").EnumerateArray().Select(f => Text(f, "address")));
        Assert.Equal(0, (await Page()).GetProperty("others").GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await Send("POST", "/api/sources/channels", new { kind = "Feed", address = "https://example.com/news.xml", title = "News" })).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send("POST", "/api/sources/channels", new { kind = "Feed", address = "https://example.com/news.xml", title = "x" })).Status);
    }

    [Fact]
    public async Task A_site_without_a_feed_is_recognised_and_shows_the_links_that_count_as_posts()
    {
        _app.Web.Serve("https://example.com/news", "<main>" + string.Concat(Enumerable.Range(1, 4).Select(i => $"<a href='/news/{i}'>The title of post number {i}</a>")) + "</main>", "text/html");
        var added = await Add("example.com/news");
        Assert.Equal(("Site", 4), (Text(added, "kind"), added.GetProperty("found")[0].GetProperty("latest").GetArrayLength()));
        Assert.Equal("Site", Text((await Page()).GetProperty("others")[0], "kind"));
    }

    [Theory]
    [InlineData("@friend.example", "Bluesky")]
    [InlineData("friend.bsky.social", "Bluesky")]
    [InlineData("https://bsky.app/profile/friend.example", "Bluesky")]
    [InlineData("@friend@social.example", "Mastodon")]
    [InlineData("https://social.example/@friend", "Mastodon")]
    public async Task Accounts_elsewhere_are_recognised_too(string typed, string kind)
    {
        foreach (var handle in new[] { "friend.example", "friend.bsky.social" })
            _app.Web.Serve("https://public.api.bsky.app/xrpc/app.bsky.actor.getProfile?actor=" + handle, $"{{\"handle\":\"{handle}\"}}", "application/json")
                .Serve($"https://public.api.bsky.app/xrpc/app.bsky.feed.getAuthorFeed?actor={handle}&limit=50&filter=posts_and_author_threads", "{\"feed\":[]}", "application/json");
        _app.Web.Serve("https://social.example/api/v1/accounts/lookup?acct=friend", "{\"id\":\"7\",\"username\":\"friend\"}", "application/json")
            .Serve("https://social.example/api/v1/accounts/7/statuses?exclude_replies=true&exclude_reblogs=true&limit=40", "[]", "application/json");
        Assert.Equal(kind, Text(await Add(typed), "kind"));
        Assert.Equal(kind, Text((await Page()).GetProperty("others")[0], "kind"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("what?")]
    [InlineData("https://x.com/home")]
    [InlineData("one.example two.example")]
    [InlineData("my favourite blog")]
    [InlineData("https://nowhere.example/")]
    public async Task What_cannot_be_followed_gives_the_reason_and_adds_nothing(string text)
    {
        var (status, body) = await Send("POST", "/api/sources/add", new { text });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.NotEqual("", Text(body!.Value, "error"));
        var page = await Page();
        Assert.Equal((0, 0), (page.GetProperty("others").GetArrayLength(), page.GetProperty("people").GetArrayLength()));
    }

    [Theory]
    [InlineData("Nitter")]
    [InlineData("Digest")]
    [InlineData("nonsense")]
    public async Task Only_kinds_that_can_be_added_are_accepted(string kind) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("POST", "/api/sources/channels", new { kind, address = Feed, title = "x" })).Status);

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
    public async Task People_are_listed_with_the_places_where_they_are_read()
    {
        Channel At(string id, ChannelState state = ChannelState.Active) => new(id, ChannelKind.Bluesky, $"https://bsky.app/profile/{id}.example", id) { PersonId = "p1", IsMirror = true, State = state };
        await _app.Store.TryCreateAsync(Documents.People, new PeopleList([new Person("p1", "One", "one"), new Person("p2", "Two", "two"), new Person("p3", "Three", "three") { IsRemoved = true }]));
        await _app.Store.TryCreateAsync(Documents.Channels, new ChannelList([At("a"), At("b", ChannelState.Dormant)]));
        var people = (await Page()).GetProperty("people").EnumerateArray().ToList();
        Assert.Equal(["One", "Two"], people.Select(p => Text(p, "name")));
        var place = Assert.Single(people[0].GetProperty("channels").EnumerateArray());
        Assert.Equal(("a", true), (Text(place, "id"), place.GetProperty("isMirror").GetBoolean()));
    }

    [Fact]
    public async Task A_channel_can_be_added_to_a_person_by_hand()
    {
        await _app.Store.TryCreateAsync(Documents.People, new PeopleList([new Person("p1", "One", "one")]));
        await Send("POST", "/api/sources/channels", new { kind = "Feed", address = Feed, title = "Their blog", personId = "p1" });
        Assert.Equal("Their blog", (await Page()).GetProperty("people")[0].GetProperty("channels")[0].GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("POST", "/api/sources/channels", new { kind = "Feed", address = Feed + "2", title = "x", personId = "nobody" })).Status);
    }

    /// <summary>A site that names the X account @one, and an account with the same handle that may be someone else's.</summary>
    private void Elsewhere()
    {
        _app.Claude.On(Step.Resolve, _ => (object)new { name = "", sites = new[] { "https://one.example/" } });
        _app.Web.Serve("https://one.example/", "<link rel=alternate type='application/rss+xml' href='/feed.xml'><a href='https://x.com/one'>x</a>", "text/html")
            .Serve("https://one.example/feed.xml", Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")))
            .Serve("https://public.api.bsky.app/xrpc/app.bsky.actor.getProfile?actor=one.bsky.social", "{\"handle\":\"one.bsky.social\"}", "application/json")
            .Serve("https://public.api.bsky.app/xrpc/app.bsky.feed.getAuthorFeed?actor=one.bsky.social&limit=50&filter=posts_and_author_threads",
                "{\"feed\":[{\"post\":{\"uri\":\"at://did:x/app.bsky.feed.post/1\",\"author\":{\"did\":\"did:x\",\"handle\":\"one.bsky.social\"},\"record\":{\"text\":\"Hi.\",\"createdAt\":\"2026-11-27T10:00:00Z\"}}}]}", "application/json");
        _app.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero));
    }

    private static IEnumerable<string?> KindsOf(JsonElement person) => person.GetProperty("channels").EnumerateArray().Select(c => Text(c, "kind")).Order();

    [Fact]
    public async Task An_x_handle_is_read_on_x_and_the_other_places_of_the_person_are_found()
    {
        Elsewhere();
        var added = await Add("@one");
        Assert.Equal(("X", "one", "Feed", 1), (Text(added, "kind"), added.GetProperty("handles")[0].GetString(), Text(added.GetProperty("also")[0], "kind"), added.GetProperty("toDecide").GetInt32()));

        var page = await Page();
        Assert.Equal(["Feed", "X"], KindsOf(page.GetProperty("people")[0]));
        var suggestion = page.GetProperty("suggestions")[0];
        Assert.False(suggestion.GetProperty("isStrong").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await Send("POST", $"/api/sources/suggestions/{Text(suggestion, "id")}/confirm")).Status);
        Assert.Equal(["Bluesky", "Feed", "X"], KindsOf((await Page()).GetProperty("people")[0]));
        Assert.Equal(HttpStatusCode.NotFound, (await Send("POST", "/api/sources/suggestions/nothing/reject")).Status);

        // The second time there is nothing new, and nobody is asked again.
        _app.Web.Requests.Clear();
        Assert.Equal(0, (await Add("one")).GetProperty("handles").GetArrayLength());
        Assert.Empty(_app.Web.Requests);
    }

    [Theory]
    [InlineData("@one @two https://x.com/three what?", 1)]
    [InlineData("one\ntwo\nthree", 0)]
    public async Task Several_handles_are_followed_at_once_and_their_other_places_looked_for_later(string text, int ignored)
    {
        var added = await Add(text);
        Assert.Equal((3, ignored), (added.GetProperty("handles").GetArrayLength(), added.GetProperty("ignored").GetArrayLength()));
        var page = await Page();
        Assert.Equal((3, 3), (page.GetProperty("queued").GetInt32(), page.GetProperty("people").GetArrayLength()));
        Assert.Empty(_app.Web.Requests);
    }

    [Fact]
    public async Task Someone_can_be_looked_for_again_with_their_site()
    {
        Elsewhere();
        await Add("@one @two");
        var (_, found) = await Send("POST", $"/api/sources/people/{Person.IdFor("one")}/resolve", new { site = "one.example" });
        Assert.Equal((1, 1), (found!.Value.GetProperty("followed").GetInt32(), found.Value.GetProperty("toDecide").GetInt32()));
        Assert.Equal(HttpStatusCode.NotFound, (await Send("POST", "/api/sources/people/nobody/resolve", new { })).Status);
    }

    [Fact]
    public async Task Reading_someone_on_x_can_be_stopped_and_started_and_the_person_removed()
    {
        await Add("@one @two");
        var one = "/api/sources/people/" + Person.IdFor("one");
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", one + "/x", new { on = false })).Status);
        Assert.Empty(KindsOf((await Page()).GetProperty("people")[0]));
        await Send("PUT", one + "/x", new { on = true });
        Assert.Equal(["X"], KindsOf((await Page()).GetProperty("people")[0]));

        Assert.Equal(HttpStatusCode.NoContent, (await Send("DELETE", one)).Status);
        Assert.Equal("two", Text(Assert.Single((await Page()).GetProperty("people").EnumerateArray()), "name"));
        Assert.Equal(HttpStatusCode.NotFound, (await Send("DELETE", one)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send("PUT", one + "/x", new { on = true })).Status);
    }

    private async Task<JsonElement> X() => await Client().GetFromJsonAsync<JsonElement>("/api/sources/x");

    [Fact]
    public async Task Nitter_is_off_and_can_be_switched()
    {
        Assert.False((await X()).GetProperty("nitter").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/nitter", new { on = true })).Status);
        Assert.True((await X()).GetProperty("nitter").GetBoolean());
    }

    [Fact]
    public async Task What_x_may_cost_is_a_setting()
    {
        Assert.Equal((0, false), ((await X()).GetProperty("people").GetInt32(), (await X()).GetProperty("hasToken").GetBoolean()));
        await Add("@one @two");
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/x/limit", new { value = 7.5 })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Send("PUT", "/api/sources/x/per-day", new { value = 8 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("PUT", "/api/sources/x/limit", new { value = -1 })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("PUT", "/api/sources/x/per-day", new { value = 4 })).Status);

        var x = await X();
        Assert.Equal((2, 7.5m, 8, false), (x.GetProperty("people").GetInt32(), x.GetProperty("monthlyLimit").GetDecimal(), x.GetProperty("perDay").GetInt32(), x.GetProperty("isLimitReached").GetBoolean()));
        await Send("PUT", "/api/sources/x/limit", new { value = 0.02 });
        Assert.True((await Page()).GetProperty("x").GetProperty("isLimitReached").GetBoolean());
    }

    [Fact]
    public async Task The_page_tells_that_there_is_a_token_but_never_shows_it()
    {
        const string token = "AAAAAAAAAAAAAAAAAAAAAAAA-very-secret-token";
        await Client().PostAsJsonAsync("/api/keys/x", new { key = token });
        var text = await Client().GetStringAsync("/api/sources");
        Assert.Contains("\"hasToken\":true", text);
        Assert.DoesNotContain("very-secret", text);
    }

    [Fact]
    public async Task Subscriptions_of_another_reader_are_imported()
    {
        const string opml = """
            <opml version="2.0"><body>
              <outline text="Tech"><outline type="rss" text="One" xmlUrl="https://one.example/feed" /><outline type="rss" text="Two" xmlUrl="https://two.example/feed" /></outline>
              <outline type="rss" text="Odd" xmlUrl="javascript:alert(1)" />
            </body></opml>
            """;
        async Task<(int, int)> Import()
        {
            var answer = await (await Client().PostAsJsonAsync("/api/sources/import", new { text = opml })).Content.ReadFromJsonAsync<JsonElement>();
            return (answer.GetProperty("added").GetInt32(), answer.GetProperty("skipped").GetInt32());
        }
        Assert.Equal((2, 1), await Import());
        Assert.Equal((0, 1), await Import());
        Assert.Equal(2, (await Page()).GetProperty("others").GetArrayLength());
    }

    [Theory]
    [InlineData("not xml")]
    [InlineData("")]
    [InlineData("<html><body>A page</body></html>")]
    [InlineData("<!DOCTYPE x [<!ENTITY a \"b\">]><opml><body>&a;</body></opml>")]
    public async Task Another_kind_of_file_is_refused_with_a_reason(string text)
    {
        var response = await Client().PostAsJsonAsync("/api/sources/import", new { text });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("OPML", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("POST", "/api/sources/import")]
    [InlineData("POST", "/api/keys/claude")]
    [InlineData("DELETE", "/api/keys/claude")]
    [InlineData("POST", "/api/me/setup")]
    [InlineData("PUT", "/api/sources/people/x/x")]
    [InlineData("DELETE", "/api/sources/people/x")]
    [InlineData("PUT", "/api/sources/x/limit")]
    [InlineData("POST", "/api/sources/add")]
    [InlineData("POST", "/api/sources/channels")]
    [InlineData("PUT", "/api/sources/channels/x")]
    [InlineData("DELETE", "/api/sources/channels/x")]
    [InlineData("PUT", "/api/sources/nitter")]
    public async Task Every_change_needs_the_apps_own_origin(string method, string path) =>
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) })).StatusCode);

    public void Dispose() => _app.Dispose();
}
