using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using YourFeed.Channels.Social;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Tests.Collecting;

/// <summary>Reading the people in the settings through X's own API.</summary>
public sealed class XTests : IDisposable
{
    private readonly CollectingWorld _world = new();
    private readonly XWeb _x = new();

    private XDesk Desk => new(_world.Store, _world.Clock);

    private async Task<RunSummary> Collect(string? token = "secret") => await new CollectionRun(_world.Store, [new XReader(_x, _world.Store, _world.Clock, token)],
        _world.Clock, await XReader.ChannelsAsync(_world.Store, token)).RunAsync();

    private string At(double hoursAgo) => _world.Clock.GetUtcNow().AddHours(-hoursAgo).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

    private object Post(string id, string text, double hoursAgo = 1, params object[] urls) => new { id, text, created_at = At(hoursAgo), entities = new { urls } };

    private static object Url(string shown, string address, string? title = null) => new { url = shown, expanded_url = address, display_url = new Uri(address).Host, title };

    [Fact]
    public async Task Nothing_is_asked_without_people_or_without_a_token()
    {
        await Collect();
        await Desk.SetHandlesAsync("someone");
        await Collect(null);
        Assert.Empty(_x.Requests);
    }

    [Fact]
    public async Task A_post_becomes_an_item_of_that_person()
    {
        await Desk.SetHandlesAsync("@SomeOne");
        _x.Posts["someone"] = [Post("1", "Cats &amp; dogs. And more.")];
        await Collect();

        var item = Assert.Single(await _world.Items());
        Assert.Equal(("Cats & dogs.", "https://x.com/SomeOne/status/1", true), (item.Title, item.Link, item.IsPost));
        var names = await ChannelDirectory.LoadAsync(_world.Store);
        Assert.Equal(("SomeOne", Person.IdFor("someone")), (names.PersonNameOf(item.ChannelId), names.PersonOf(item.ChannelId)));
    }

    [Fact]
    public async Task The_token_is_sent_and_replies_and_reposts_are_not_asked_for()
    {
        await Desk.SetHandlesAsync("someone");
        await Collect();
        Assert.All(_x.Requests, r => Assert.Equal("secret", r.Token));
        Assert.Contains("exclude=replies,retweets", _x.Reads.Single().Address.Query);
    }

    [Fact]
    public async Task A_link_leads_to_its_page_and_short_links_are_not_shown()
    {
        await Desk.SetHandlesAsync("someone");
        _x.Posts["someone"] =
        [
            Post("1", "Read this https://t.co/a", 1, Url("https://t.co/a", "https://example.com/page")),
            Post("2", "Look at that https://t.co/b", 1, Url("https://t.co/b", "https://twitter.com/other/status/9")),
            Post("3", "https://t.co/c", 1, Url("https://t.co/c", "https://example.com/c", "The page's name")),
        ];
        await Collect();
        var items = (await _world.Items()).ToDictionary(i => i.Title, i => i.Link);
        Assert.Equal("https://example.com/page", items["Read this"]);
        Assert.Equal("https://x.com/someone/status/2", items["Look at that"]);
        Assert.Equal("https://example.com/c", items["The page's name"]);
    }

    [Fact]
    public async Task A_long_post_is_read_whole()
    {
        await Desk.SetHandlesAsync("someone");
        _x.Posts["someone"] = [new { id = "1", text = "The start…", created_at = At(1), note_tweet = new { text = "The start. The end." } }];
        await Collect();
        Assert.Contains("The end.", (await _world.Items()).Single().Excerpt);
    }

    [Fact]
    public async Task The_first_read_goes_back_a_day_and_later_ones_to_the_last_read()
    {
        await Desk.SetHandlesAsync("someone");
        var start = _world.Clock.GetUtcNow();
        await Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        await Collect();
        _world.Clock.Advance(TimeSpan.FromDays(20));
        await Collect();
        Assert.Equal([start.AddDays(-1), start.AddMinutes(-1), start.AddHours(2).AddDays(17)], _x.Reads.Select(XWeb.StartOf));
    }

    [Fact]
    public async Task After_a_failure_the_next_read_starts_where_the_last_good_one_ended()
    {
        await Desk.SetHandlesAsync("someone");
        var start = _world.Clock.GetUtcNow();
        await Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        _x.Status = 503;
        await Collect();
        _x.Status = 200;
        _world.Clock.Advance(TimeSpan.FromHours(2));
        await Collect();
        Assert.Equal(start.AddMinutes(-1), XWeb.StartOf(_x.Reads.Last()));
    }

    [Fact]
    public async Task Accounts_are_looked_up_together_and_only_once()
    {
        await Desk.SetHandlesAsync("one two three");
        await Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        await Collect();
        Assert.Single(_x.Lookups);
        await Desk.SetHandlesAsync("one two three four");
        await Collect();
        Assert.Equal("?usernames=four", _x.Lookups.Last().Address.Query);
    }

    [Fact]
    public async Task An_account_that_does_not_exist_says_so_and_is_not_paid_for_or_asked_for_again()
    {
        await Desk.SetHandlesAsync("one gone");
        _x.Missing.Add("gone");
        var summary = await Collect();
        await Collect();
        Assert.Equal((2, 1), (summary.Channels, summary.Failed));
        Assert.Single(_x.Lookups);
        Assert.Equal(0.01m, (await Desk.GetAsync()).Spent);
    }

    [Fact]
    public async Task One_person_is_read_up_to_the_daily_number()
    {
        await Desk.SetHandlesAsync("someone");
        await Desk.SetPerDayAsync(10);
        _x.Posts["someone"] = [.. Enumerable.Range(1, 30).Select(i => Post($"{i}", $"Post number {i}", 1))];
        for (var i = 0; i < 5; i++) { await Collect(); _world.Clock.Advance(TimeSpan.FromHours(2)); }
        Assert.Equal(10, (await _world.Items()).Count);
        Assert.Single(_x.Reads);

        _world.Clock.Advance(TimeSpan.FromHours(12));
        await Collect();
        Assert.Equal(2, _x.Reads.Count());
    }

    [Fact]
    public async Task What_is_read_is_counted_and_the_monthly_limit_is_never_passed()
    {
        await Desk.SetHandlesAsync("a b c d");
        await Desk.SetLimitAsync(0.10m);
        foreach (var h in "abcd") _x.Posts[$"{h}"] = [.. Enumerable.Range(1, 30).Select(i => Post($"{h}{i}", $"Post {h} {i}"))];
        await Collect();
        // Four accounts for a cent each and ten posts for half a cent each. X returns no fewer than five, so the last cent stays.
        Assert.Equal((0.09m, 10), ((await Desk.GetAsync()).Spent, (await _world.Items()).Count));

        await Collect();
        Assert.Equal(0.09m, (await Desk.GetAsync()).Spent);
        Assert.Single(_x.Reads);
        _world.Clock.Advance(TimeSpan.FromDays(10));
        await Collect();
        Assert.Equal((0.10m, 3), ((await Desk.GetAsync()).Spent, _x.Reads.Count())); // a new month
    }

    [Fact]
    public async Task A_limit_below_the_price_of_the_accounts_means_no_request()
    {
        await Desk.SetHandlesAsync("a b");
        await Desk.SetLimitAsync(0.01m);
        await Collect();
        Assert.Empty(_x.Requests);
    }

    [Theory]
    [InlineData(401, "token")]
    [InlineData(402, "credit")]
    public async Task When_x_refuses_the_app_the_reason_is_plain_and_nobody_else_is_asked_for(int status, string word)
    {
        await Desk.SetHandlesAsync("a b c");
        _x.Status = status;
        await Collect();
        Assert.Single(_x.Requests);
        Assert.All((await _world.Store.ReadAsync<HealthList>(Documents.Health))!.Value.Channels.Values, h => Assert.Contains(word, h.LastError));
    }

    [Fact]
    public async Task Someone_read_on_x_is_covered_and_not_read_through_nitter()
    {
        await Desk.SetHandlesAsync("someone");
        await _world.Store.UpdateAsync<Settings>(Documents.Settings, s => s! with { Nitter = s.Nitter with { On = true } });
        var person = Assert.Single((await new SourcesDesk(_world.Store, _world.Clock).PageAsync()).People);
        Assert.Equal((true, ChannelKind.X), (person.IsCovered, person.Channels.Single().Channel.Kind));
        Assert.Empty(await NitterReader.ChannelsAsync(_world.Store, _world.Clock));
    }

    [Fact]
    public async Task The_list_is_read_as_it_is_pasted_and_what_is_no_handle_is_named()
    {
        Assert.Equal(["what?"], await Desk.SetHandlesAsync("'@One\n'@two_\nhttps://x.com/three, ONE what?"));
        Assert.Equal(["One", "two_", "three"], (await Desk.GetAsync()).Handles);
        await Desk.SetHandlesAsync("two_");
        Assert.Equal(["two_"], (await Desk.GetAsync()).Handles);
        Assert.Equal(3, (await _world.Store.ReadAsync<PeopleList>(Documents.People))!.Value.People.Count);
    }

    public void Dispose() => _world.Dispose();

    /// <summary>X, answering the two requests the app makes.</summary>
    private sealed class XWeb : IWebFetcher
    {
        public Dictionary<string, object[]> Posts { get; } = [];
        public HashSet<string> Missing { get; } = [];
        public int Status { get; set; } = 200;
        public List<SourceRequest> Requests { get; } = [];
        public IEnumerable<SourceRequest> Lookups => Requests.Where(r => r.Address.AbsolutePath == "/2/users/by");
        public IEnumerable<SourceRequest> Reads => Requests.Where(r => r.Address.AbsolutePath.EndsWith("/tweets"));
        public static DateTimeOffset StartOf(SourceRequest r) => DateTimeOffset.Parse(HttpUtility.ParseQueryString(r.Address.Query)["start_time"]!);

        public Task<SourceResponse> FetchAsync(SourceRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            if (Status != 200) throw new FetchException("no") { Status = Status };
            var query = HttpUtility.ParseQueryString(request.Address.Query);
            object answer;
            if (request.Address.AbsolutePath == "/2/users/by")
            {
                var asked = query["usernames"]!.Split(',');
                answer = new { data = asked.Where(u => !Missing.Contains(u)).Select(u => new { id = "id-" + u.ToLowerInvariant(), username = u, name = u }) };
            }
            else
            {
                var posts = Posts.GetValueOrDefault(request.Address.Segments[^2].Trim('/')["id-".Length..]) ?? [];
                answer = new { data = posts.Take(int.Parse(query["max_results"]!)) };
            }
            return Task.FromResult(new SourceResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(answer)), "application/json", request.Address));
        }
    }
}
