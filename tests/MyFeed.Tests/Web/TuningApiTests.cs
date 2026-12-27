using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Editing;
using MyFeed.Core.Sources;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Tests.Web;

/// <summary>Tuning over HTTP.</summary>
public sealed class TuningApiTests : IDisposable
{
    private readonly WebApp _app = new();

    private HttpClient Client()
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");
        return client;
    }

    private async Task<JsonElement> Get(string path) => await Client().GetFromJsonAsync<JsonElement>(path);

    private async Task<HttpStatusCode> Send(string method, string path, object? body = null) =>
        (await Client().SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(body ?? new { }) })).StatusCode;

    private Task Sources() => Task.WhenAll(
        _app.Store.TryCreateAsync(Documents.People, new PeopleList([new Person("p", "Ann", "ann")])),
        _app.Store.TryCreateAsync(Documents.Channels, new ChannelList([
            new Channel("a", ChannelKind.Feed, "https://a.example/feed", "A") { PersonId = "p" }, new Channel("b", ChannelKind.Feed, "https://b.example/feed", "B")])),
        _app.Store.TryCreateAsync(Documents.Health, new HealthList(new Dictionary<string, ChannelHealth>
        {
            ["a"] = new() { NewestEntry = _app.Clock.GetUtcNow().AddDays(-100), LastSuccess = _app.Clock.GetUtcNow(), UsualDays = 1 },
            ["b"] = new() { Failures = 9, LastError = "The page was not found (404)." },
        })),
        _app.Store.TryCreateAsync(Documents.Counts, new SourceCounts(_app.Clock.GetUtcNow(), new Dictionary<string, SourceCount> { ["a"] = new(20, 1) })));

    [Fact]
    public async Task People_and_channels_are_weighted()
    {
        await Sources();
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/sources/people/p/weight", new { weight = "Boost" }));
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/sources/channels/b/weight", new { weight = "Mute" }));
        var page = await Get("/api/sources");
        Assert.Equal(("Boost", "Mute"), (page.GetProperty("people")[0].GetProperty("weight").GetString(), page.GetProperty("others")[0].GetProperty("weight").GetString()));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("people")[0].GetProperty("channels")[0].GetProperty("weight").ValueKind);

        await Send("PUT", "/api/sources/people/p/weight", new { weight = (string?)null });
        Assert.Equal(JsonValueKind.Null, (await Get("/api/sources")).GetProperty("people")[0].GetProperty("weight").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, await Send("PUT", "/api/sources/people/p/weight", new { weight = "Enormous" }));
        Assert.Equal(HttpStatusCode.NotFound, await Send("PUT", "/api/sources/people/nobody/weight", new { weight = "Boost" }));
    }

    [Fact]
    public async Task Sources_show_their_counts_health_and_suggestions()
    {
        await Sources();
        var page = await Get("/api/sources");
        var a = page.GetProperty("people")[0].GetProperty("channels")[0];
        Assert.Equal((20, 1, "Mute", "ThisYear", true), (a.GetProperty("received").GetInt32(), a.GetProperty("kept").GetInt32(), a.GetProperty("suggested").GetString(), a.GetProperty("group").GetString(), a.GetProperty("isUnusuallySilent").GetBoolean()));
        Assert.Equal("Broken", page.GetProperty("others")[0].GetProperty("group").GetString());
    }

    [Fact]
    public async Task Dead_sources_can_be_removed_from_the_page_and_brought_back()
    {
        await Sources();
        Assert.Equal(HttpStatusCode.OK, await Send("POST", "/api/sources/remove-dead"));
        var page = await Get("/api/sources");
        Assert.Equal(("Removed", 0), (page.GetProperty("canUndo").GetString(), page.GetProperty("others").GetArrayLength()));
        Assert.Equal(HttpStatusCode.OK, await Send("POST", "/api/sources/archive-dead/undo"));
        page = await Get("/api/sources");
        Assert.Equal((JsonValueKind.Null, 1), (page.GetProperty("canUndo").ValueKind, page.GetProperty("others").GetArrayLength()));
    }

    [Fact]
    public async Task Dead_sources_are_archived_restored_and_undone()
    {
        await Sources();
        Assert.Equal(1, JsonDocument.Parse(await (await Client().PostAsJsonAsync("/api/sources/archive-dead", new { })).Content.ReadAsStringAsync()).RootElement.GetProperty("archived").GetInt32());
        Assert.Equal("Archived", (await Get("/api/sources")).GetProperty("canUndo").GetString());
        Assert.Equal(HttpStatusCode.OK, await Send("POST", "/api/sources/archive-dead/undo"));
        Assert.Equal(JsonValueKind.Null, (await Get("/api/sources")).GetProperty("canUndo").ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, await Send("POST", "/api/sources/channels/a/archive"));
        Assert.Equal(HttpStatusCode.NoContent, await Send("POST", "/api/sources/channels/a/restore"));
        Assert.Equal(HttpStatusCode.NotFound, await Send("POST", "/api/sources/channels/a/restore"));
    }

    [Fact]
    public async Task Topics_are_managed()
    {
        Assert.Equal(HttpStatusCode.NoContent, await Send("POST", "/api/tuning/topics", new { name = "Databases" }));
        Assert.Equal(HttpStatusCode.Conflict, await Send("POST", "/api/tuning/topics", new { name = "databases" }));
        var topic = (await Get("/api/tuning")).GetProperty("topics")[0];
        var id = topic.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/tuning/topics/" + id, new { name = "Storage", weight = "Boost" }));
        topic = (await Get("/api/tuning")).GetProperty("topics")[0];
        Assert.Equal(("Storage", "Boost"), (topic.GetProperty("name").GetString(), topic.GetProperty("weight").GetString()));
        Assert.Equal(HttpStatusCode.NoContent, await Send("DELETE", "/api/tuning/topics/" + id));
        Assert.Equal(HttpStatusCode.NotFound, await Send("DELETE", "/api/tuning/topics/" + id));
    }

    [Fact]
    public async Task How_much_and_the_limit_per_person_are_set()
    {
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/tuning/how-much", new { value = "Less" }));
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/tuning/per-person", new { value = 3 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send("PUT", "/api/tuning/how-much", new { value = "Lots" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send("PUT", "/api/tuning/per-person", new { value = 0 }));
        Assert.Equal(6, (await Get("/api/tuning")).GetProperty("editionHour").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/tuning/edition-hour", new { value = 18 }));
        foreach (var wrong in new[] { -1, 24, 6.5m }) Assert.Equal(HttpStatusCode.BadRequest, await Send("PUT", "/api/tuning/edition-hour", new { value = wrong }));
        Assert.Equal(18, (await Get("/api/tuning")).GetProperty("editionHour").GetInt32());
        var page = await Get("/api/tuning");
        Assert.Equal(("Less", 3), (page.GetProperty("howMuch").GetString(), page.GetProperty("perPerson").GetInt32()));
    }

    [Fact]
    public async Task Learned_sentences_are_shown_edited_and_deleted()
    {
        await _app.Store.TryCreateAsync(Documents.Learned, new Learned([new LearnedSentence("x", "Likes Ann.", false), new LearnedSentence("y", "Likes Bob.", false)], [], null));
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/tuning/learned/x", new { text = "Likes Ann a lot." }));
        Assert.Equal(HttpStatusCode.NoContent, await Send("DELETE", "/api/tuning/learned/y"));
        var learned = Assert.Single((await Get("/api/tuning")).GetProperty("learned").EnumerateArray());
        Assert.Equal(("Likes Ann a lot.", true), (learned.GetProperty("text").GetString(), learned.GetProperty("isMine").GetBoolean()));
        Assert.Equal(HttpStatusCode.NotFound, await Send("DELETE", "/api/tuning/learned/y"));
    }

    [Fact]
    public async Task The_spending_limit_and_models_are_set()
    {
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/tuning/limit", new { value = 12.5 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send("PUT", "/api/tuning/limit", new { value = -1 }));
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/tuning/models/edition", new { value = "claude-sonnet-5-6" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send("PUT", "/api/tuning/models/edition", new { value = "gpt" }));
        var page = await Get("/api/tuning");
        Assert.Equal(12.5, page.GetProperty("limit").GetDouble());
        var edition = page.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("step").GetString() == Step.Edition);
        Assert.Equal(("claude-sonnet-5-6", 3), (edition.GetProperty("model").GetString(), edition.GetProperty("costs").GetArrayLength()));
    }

    [Fact]
    public async Task Feedback_is_given_taken_back_and_explained()
    {
        await _app.Store.TryCreateAsync(Documents.Story("s"), new Story("s", "Story", "", "", false, [new StorySource("i", "b", "B", "T", null, "", default, default, false)]) { Reason = "Widely covered" });
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/feedback/s", new { value = 1 }));
        var story = await Get("/api/stories/s");
        Assert.Equal((1, "Widely covered"), (story.GetProperty("feedback").GetInt32(), story.GetProperty("why").GetProperty("reason").GetString()));
        Assert.Equal(HttpStatusCode.NoContent, await Send("PUT", "/api/feedback/s", new { value = 0 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send("PUT", "/api/feedback/s", new { value = 5 }));
    }

    [Theory]
    [InlineData("PUT", "/api/feedback/s")]
    [InlineData("PUT", "/api/sources/people/p/weight")]
    [InlineData("POST", "/api/sources/archive-dead")]
    [InlineData("POST", "/api/sources/remove-dead")]
    [InlineData("POST", "/api/tuning/topics")]
    [InlineData("PUT", "/api/tuning/limit")]
    [InlineData("POST", "/api/edition/build")]
    public async Task Every_change_needs_the_apps_own_origin(string method, string path) =>
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) })).StatusCode);

    public void Dispose() => _app.Dispose();
}
