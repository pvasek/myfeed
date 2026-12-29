using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MyFeed.Core;
using MyFeed.Core.Access;
using MyFeed.Core.Asking;
using MyFeed.Core.Fetching;
using MyFeed.Tests.Collecting;

namespace MyFeed.Tests.Web;

/// <summary>An edition that a reader asks for on the Settings page.</summary>
public sealed class EditionBuildTests : IDisposable
{
    private const string Admin = "admin@example.com", Friend = "friend@example.com", Key = "sk-ant-api03-friends-own-key-1234", Feed = "https://friend.example/feed";
    private readonly WebApp _app = new() { EnvironmentName = "Production" };

    public EditionBuildTests()
    {
        _app.Settings["Auth:Bypass"] = "false";
        _app.Settings["Auth:AdminEmail"] = Admin;
        _app.ClaudeKeys.NeedsKey = true;
        Send(Admin, HttpMethod.Post, "/api/access", new { email = Friend }).Wait();
        Send(Friend, HttpMethod.Post, "/api/sources/channels", new { kind = "Feed", address = Feed, title = "Friend's blog" }).Wait();
        _app.Web.Serve(Feed, Feeds.Rss(("1", "First", "Wed, 31 Dec 2025 10:00:00 GMT")));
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

    private async Task<string> State(string email) => (await Get(email, "/api/edition/build")).GetProperty("state").GetString()!;

    private async Task Start(string email) => Assert.Equal(HttpStatusCode.Accepted, (await Send(email, HttpMethod.Post, "/api/edition/build", new { })).StatusCode);

    private async Task<string> Outcome(string email)
    {
        for (var i = 0; i < 500; i++)
        {
            if (await State(email) is not "Running" and var state) return state;
            await Task.Delay(20);
        }
        return "Running";
    }

    private async Task<string[]> Front(string email) =>
        [.. (await Get(email, "/api/front")).GetProperty("tiles").EnumerateArray().Select(t => t.GetProperty("title").GetString()!)];

    [Fact]
    public async Task Reads_the_sources_and_builds_an_edition_with_the_readers_own_key_and_for_nobody_else()
    {
        await Send(Friend, HttpMethod.Post, "/api/keys/claude", new { key = Key });
        Assert.Equal("None", await State(Friend));

        await Start(Friend);

        Assert.Equal("Built", await Outcome(Friend));
        Assert.Equal(["First"], await Front(Friend));
        Assert.Equal([Key], _app.ClaudeKeys.Opened.Distinct());
        Assert.NotEmpty(_app.Claude.CallsTo(Step.Edition));
        Assert.Equal("None", await State(Admin));
        Assert.Empty(await Front(Admin));
    }

    [Fact]
    public async Task Writes_the_full_summaries_too_so_that_a_story_opens_ready()
    {
        var text = string.Concat(Enumerable.Repeat("<p>This paragraph has enough words in it to look like a real article to a reader. </p>", 30));
        _app.Web.Serve("https://example.com/1", $"<html><head><title>First</title></head><body><article><h1>First</h1>{text}</article></body></html>", "text/html; charset=utf-8");
        await Send(Friend, HttpMethod.Post, "/api/keys/claude", new { key = Key });
        _app.Claude.On(Step.Explain, _ => new
        {
            sections = new[] { new { title = "What happened", paragraphs = new[] { "It got faster." }, points = Array.Empty<string>(), code = "" } },
            diagram = new { title = "", inOrder = false, boxes = Array.Empty<object>(), caption = "" }, numbers = Array.Empty<object>(), forYou = "", uncertain = "", inShort = "Faster.",
        });
        await Start(Friend);
        Assert.Equal("Built", await Outcome(Friend));

        var id = (await Get(Friend, "/api/front")).GetProperty("tiles")[0].GetProperty("storyId").GetString();
        var story = await Get(Friend, "/api/stories/" + id);
        Assert.Equal("Faster.", story.GetProperty("explainer").GetProperty("inShort").GetString());
        Assert.False(story.GetProperty("explainerIsDue").GetBoolean());
    }

    [Fact]
    public async Task Says_when_there_is_nothing_new_and_forgets_it_after_an_hour()
    {
        await Start(Friend);
        await Outcome(Friend);
        await Start(Friend);
        Assert.Equal("NothingNew", await Outcome(Friend));
        _app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal("None", await State(Friend));
    }

    [Fact]
    public async Task A_second_press_does_not_start_a_second_build()
    {
        using var goOn = new ManualResetEventSlim();
        _app.Web.Serve(Feed, r =>
        {
            goOn.Wait(TimeSpan.FromSeconds(10));
            return new SourceResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(Feeds.Rss(("1", "First", "Wed, 31 Dec 2025 10:00:00 GMT"))), "application/xml", r.Address);
        });
        await Start(Friend);
        await Start(Friend);
        Assert.Equal("Running", await State(Friend));
        goOn.Set();
        Assert.Equal("Built", await Outcome(Friend));
        Assert.Single(_app.Web.Requests, r => r.Address.AbsoluteUri == Feed);
    }

    [Fact]
    public async Task Leaves_a_feed_alone_that_the_collector_is_working_on()
    {
        await using var _ = new Held((await _app.StoreOf(Friend).TryAcquireLeaseAsync(Documents.RunLease, TimeSpan.FromSeconds(60)))!);
        await Start(Friend);
        Assert.Equal("Busy", await Outcome(Friend));
        Assert.Empty(_app.Web.Requests);
    }

    [Fact]
    public async Task A_build_that_breaks_says_so_and_can_be_started_again()
    {
        await _app.StoreOf(Friend).TryCreateAsync(Documents.Health, "not a list");
        await Start(Friend);
        Assert.Equal("Failed", await Outcome(Friend));
        await Start(Friend);
        Assert.Equal("Failed", await Outcome(Friend));
    }

    private sealed class Held(MyFeed.Storage.ILease lease) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await lease.ReleaseAsync();
    }
}
