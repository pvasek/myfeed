using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Editing;
using MyFeed.Storage;
using MyFeed.Tests.Editing;

namespace MyFeed.Tests.Web;

/// <summary>The reading module over HTTP, as the browser uses it.</summary>
public sealed class ReadingApiTests : IDisposable
{
    private static readonly DateTimeOffset Slot = new(2026, 11, 28, 5, 0, 0, TimeSpan.Zero);
    private readonly WebApp _app = new();

    public ReadingApiTests()
    {
        _app.Clock.SetUtcNow(Slot.AddHours(1));
        var story = new Story("s1", "The story", "Subtitle", "AI", false, [new StorySource("i1", "c", "Example", "Title", "https://example.com/1", "", Slot, Slot, false)])
        { Summary = new Summary("The summary.", true, "x"), FirstSeen = Slot, Updated = Slot };
        _app.Store.TryCreateAsync(Documents.Story("s1"), story).Wait();
        _app.Store.TryCreateAsync(Documents.Edition(Slot), new Edition(Slot, Slot,
            [new Tile("s1", "The story", "Subtitle", "AI", 1, false, false) { Items = ["i1"], Outlets = ["Example"], Link = "https://example.com/1", Newest = Slot }],
            [new LeftOutItem("i2", "An ad", null, "Example", "Sells something", "marketing")])).Wait();
    }

    private HttpClient Client()
    {
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");
        return client;
    }

    private async Task<JsonElement> Get(string path) => await Client().GetFromJsonAsync<JsonElement>(path);

    private async Task<HttpStatusCode> Send(HttpMethod method, string path, object? body = null) =>
        (await Client().SendAsync(new HttpRequestMessage(method, path) { Content = JsonContent.Create(body ?? new { }) })).StatusCode;

    [Fact]
    public async Task The_front_page_has_everything_a_tile_shows()
    {
        var front = await Get("/api/front");
        var tile = front.GetProperty("tiles")[0];
        Assert.Equal(("s1", "The story", "Example", "https://example.com/1", false), (tile.GetProperty("storyId").GetString(), tile.GetProperty("title").GetString(),
            tile.GetProperty("outlets")[0].GetString(), tile.GetProperty("link").GetString(), tile.GetProperty("isUpdated").GetBoolean()));
        Assert.Equal("marketing", front.GetProperty("leftOut")[0].GetProperty("category").GetString());
        Assert.Equal(7, front.GetProperty("days").GetArrayLength());
    }

    [Fact]
    public async Task Visiting_marking_read_and_undo_work_over_http()
    {
        var newest = (await Get("/api/front")).GetProperty("newest").GetDateTimeOffset();
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Post, "/api/visit", new { newest }));
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Post, "/api/read", new { newest }));
        Assert.Equal(0, (await Get("/api/front")).GetProperty("tiles").GetArrayLength());
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Post, "/api/read/undo"));
        Assert.Equal(1, (await Get("/api/front")).GetProperty("tiles").GetArrayLength());
    }

    [Fact]
    public async Task Looking_at_the_front_page_changes_nothing_by_itself()
    {
        await Get("/api/front");
        Assert.Null(await _app.Store.ReadAsync<object>(Documents.ReaderState));
    }

    [Fact]
    public async Task A_story_has_its_summary_and_sources()
    {
        var story = await Get("/api/stories/s1");
        Assert.Equal(("The story", "The summary.", true), (story.GetProperty("title").GetString(), story.GetProperty("summary").GetString(), story.GetProperty("fromExcerpts").GetBoolean()));
        Assert.Equal(("Example", "https://example.com/1", false), (story.GetProperty("sources")[0].GetProperty("outlet").GetString(),
            story.GetProperty("sources")[0].GetProperty("link").GetString(), story.GetProperty("sources")[0].GetProperty("isNew").GetBoolean()));
    }

    [Theory]
    [InlineData("/api/stories/nothing")]
    [InlineData("/api/stories/..%2Fuser%2Fstate")]
    [InlineData("/api/stories/%20")]
    public async Task An_unknown_story_is_not_found(string path) => Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync(path)).StatusCode);

    [Fact]
    public async Task Opening_an_original_over_http_marks_it_and_its_story()
    {
        await _app.Store.TryCreateAsync(Documents.Placed, new PlacedItems(new Dictionary<string, PlacedItems.Place> { ["i1"] = new("s1", Slot), ["i2"] = new(null, Slot) }));
        async Task<string?> Open(string id) =>
            (await (await Client().PostAsJsonAsync($"/api/items/{id}/open", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("storyId").GetString();

        Assert.Null(await Open("i2"));
        Assert.Equal("s1", await Open("i1"));

        var front = await Get("/api/front");
        Assert.True(front.GetProperty("leftOut")[0].GetProperty("isRead").GetBoolean());
        Assert.True(front.GetProperty("tiles")[0].GetProperty("isRead").GetBoolean());
        var source = (await Get("/api/stories/s1")).GetProperty("sources")[0];
        Assert.Equal(("i1", true), (source.GetProperty("itemId").GetString(), source.GetProperty("isRead").GetBoolean()));
    }

    [Fact]
    public async Task Saving_works_over_http()
    {
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Put, "/api/saved/s1"));
        Assert.Equal("s1", (await Get("/api/saved")).GetProperty("stories")[0].GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Put, "/api/saved/nothing"));
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Delete, "/api/saved/s1"));
        Assert.Equal(0, (await Get("/api/saved")).GetProperty("stories").GetArrayLength());
    }

    [Fact]
    public async Task Read_stories_are_served()
    {
        Assert.Equal(0, (await Get("/api/read-stories")).GetProperty("stories").GetArrayLength());
        await Send(HttpMethod.Post, "/api/stories/s1/open");
        var story = (await Get("/api/read-stories")).GetProperty("stories")[0];
        Assert.Equal(("s1", true), (story.GetProperty("id").GetString(), story.GetProperty("isRead").GetBoolean()));
        Assert.Equal(0, (await Get("/api/read-stories?before=2020-01-01T00%3A00%3A00.1234567%2B00%3A00")).GetProperty("stories").GetArrayLength());
    }

    [Fact]
    public async Task Keeping_works_over_http()
    {
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Post, "/api/kept/i2"));
        Assert.True((await Get("/api/front")).GetProperty("leftOut")[0].GetProperty("isKept").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Post, "/api/kept/..%2Fx"));
    }

    [Fact]
    public async Task A_day_is_served_and_a_bad_date_is_not()
    {
        Assert.Equal("s1", (await Get("/api/days/2026-11-28")).GetProperty("tiles")[0].GetProperty("storyId").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/api/days/yesterday")).StatusCode);
    }

    [Fact]
    public async Task Opening_a_story_is_recorded()
    {
        Assert.Equal(HttpStatusCode.NoContent, await Send(HttpMethod.Post, "/api/stories/s1/open"));
        Assert.Contains("\"open\"", System.Text.Encoding.UTF8.GetString((await _app.Store.ReadBytesAsync(Documents.Events(_app.Clock.GetUtcNow())))!));
    }

    [Theory]
    [InlineData("/api/front", "tiles")]
    [InlineData("/api/days/2026-11-28", "tiles")]
    [InlineData("/api/saved", "stories")]
    public async Task Every_list_of_stories_says_which_were_read(string path, string list)
    {
        async Task<bool> IsRead() => JsonDocument.Parse(await _app.CreateClient().GetStringAsync(path)).RootElement.GetProperty(list)[0].GetProperty("isRead").GetBoolean();
        await Send(HttpMethod.Put, "/api/saved/s1");
        Assert.False(await IsRead());
        await Send(HttpMethod.Post, "/api/stories/s1/open");
        Assert.True(await IsRead());
    }

    [Theory]
    [InlineData("POST", "/api/visit")]
    [InlineData("POST", "/api/read")]
    [InlineData("POST", "/api/read/undo")]
    [InlineData("PUT", "/api/saved/s1")]
    [InlineData("DELETE", "/api/saved/s1")]
    [InlineData("POST", "/api/kept/i2")]
    [InlineData("POST", "/api/stories/s1/open")]
    [InlineData("POST", "/api/stories/s1/ask")]
    [InlineData("POST", "/api/stories/s1/explainer")]
    public async Task Every_change_needs_the_apps_own_origin(string method, string path) =>
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) })).StatusCode);

    [Fact]
    public async Task An_answer_is_streamed_line_by_line()
    {
        _app.Claude.On(Step.Ask, _ => _app.Claude.Raw("Because of it."));
        var response = await Client().PostAsJsonAsync("/api/stories/s1/ask", new { question = "Why?" });

        var lines = (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.Equal("Because of it.", string.Concat(lines.Where(l => l.TryGetProperty("text", out _)).Select(l => l.GetProperty("text").GetString())));
        Assert.True(lines[^1].GetProperty("done").GetBoolean());
    }

    private static readonly object Explained = new
    {
        sections = new[] { new { title = "What happened", paragraphs = new[] { "It got faster." }, points = Array.Empty<string>(), code = "" } },
        diagram = new { title = "", inOrder = false, boxes = Array.Empty<object>(), caption = "" }, numbers = Array.Empty<object>(), forYou = "Try it.", uncertain = "", inShort = "It is faster.",
    };

    [Fact]
    public async Task A_story_with_enough_text_is_explained_when_asked_and_has_it_from_then_on()
    {
        Assert.False((await Get("/api/stories/s1")).GetProperty("explainerIsDue").GetBoolean());
        await _app.Store.TryCreateAsync(Documents.Article("i1"), new Article(TextKind.Full, new string('x', 5000), null));
        Assert.True((await Get("/api/stories/s1")).GetProperty("explainerIsDue").GetBoolean());

        _app.Claude.On(Step.Explain, _ => Explained);
        var written = await (await Client().PostAsJsonAsync("/api/stories/s1/explainer", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Try it.", written.GetProperty("explainer").GetProperty("forYou").GetString());

        var story = await Get("/api/stories/s1");
        Assert.False(story.GetProperty("explainerIsDue").GetBoolean());
        Assert.Equal("It got faster.", story.GetProperty("explainer").GetProperty("sections")[0].GetProperty("paragraphs")[0].GetString());
        Assert.Equal("It is faster.", story.GetProperty("explainer").GetProperty("inShort").GetString());
    }

    [Fact]
    public async Task An_explainer_that_could_not_be_written_says_why()
    {
        await _app.Store.TryCreateAsync(Documents.Article("i1"), new Article(TextKind.Full, new string('x', 5000), null));
        _app.Claude.On(Step.Explain, _ => _app.Claude.Raw("", ClaudeStop.Refused));
        var response = await Client().PostAsJsonAsync("/api/stories/s1/explainer", new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Claude declined to answer.", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_story_that_does_not_exist_is_not_explained() =>
        Assert.Equal(HttpStatusCode.NotFound, await Send(HttpMethod.Post, "/api/stories/nothing/explainer"));

    [Fact]
    public async Task A_refused_question_is_explained()
    {
        var response = await Client().PostAsJsonAsync("/api/stories/s1/ask", new { question = "" });
        var line = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Contains("1,000 characters", line.GetProperty("error").GetString());
    }

    [Fact]
    public async Task An_unknown_api_address_is_not_the_page() =>
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/api/nothing")).StatusCode);

    public void Dispose() => _app.Dispose();
}
