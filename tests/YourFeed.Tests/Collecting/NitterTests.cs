using YourFeed.Channels.Social;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Tests.Collecting;

public sealed class NitterTests : IDisposable
{
    private const string One = "https://one.example/someone/rss", Two = "https://two.example/someone/rss";
    private readonly CollectingWorld _world = new();

    private static string Feed(params (string Id, string Title, string Body)[] posts) => "<rss><channel><title>Someone / @someone</title>" + string.Concat(posts.Select(p =>
        $"<item><guid>https://one.example/someone/status/{p.Id}#m</guid><link>https://one.example/someone/status/{p.Id}#m</link><title>{p.Title}</title><pubDate>Fri, 27 Nov 2026 10:00:00 GMT</pubDate><description>{System.Net.WebUtility.HtmlEncode(p.Body)}</description></item>")) + "</channel></rss>";

    private async Task SwitchOn(bool on = true, params string[] instances) => await _world.Store.UpdateAsync<Settings>(Documents.Settings, s =>
        (s ?? new Settings()) with { Nitter = new NitterSettings(on, instances.Length > 0 ? instances : ["one.example", "two.example"]) });

    private Task Follow(string handle = "someone") => _world.Store.UpdateAsync<PeopleList>(Documents.People, p =>
        new PeopleList([.. (p ?? PeopleList.Empty).People, new Person(Person.IdFor(handle), handle, handle)]));

    private NitterReader Reader(Func<TimeSpan, Task>? wait = null) => new(_world.Web, _world.Store, _world.Clock, wait ?? (_ => Task.CompletedTask));

    private async Task<RunSummary> Collect() =>
        await new CollectionRun(_world.Store, [Reader()], _world.Clock, await NitterReader.ChannelsAsync(_world.Store, _world.Clock)).RunAsync();

    [Fact]
    public async Task Off_means_no_request_at_all()
    {
        await Follow();
        await Collect();
        await SwitchOn(false);
        await Collect();
        Assert.Empty(_world.Web.Requests);
    }

    [Fact]
    public async Task It_is_off_unless_switched_on() => Assert.False(new Settings().Nitter.On);

    [Fact]
    public async Task Switched_on_it_reads_people_with_no_other_active_channel()
    {
        await Follow(); await Follow("covered"); await Follow("quiet"); await Follow("dormant");
        Channel Of(string handle, ChannelState state = ChannelState.Active) => new(handle, ChannelKind.Feed, $"https://{handle}.example/feed", handle) { PersonId = Person.IdFor(handle), State = state };
        await _world.Store.TryCreateAsync(Documents.Channels, new ChannelList([Of("covered"), Of("quiet"), Of("dormant", ChannelState.Dormant)]));
        await _world.Store.TryCreateAsync(Documents.Health, new HealthList(new Dictionary<string, ChannelHealth> { ["quiet"] = new() { NewestEntry = _world.Clock.GetUtcNow().AddDays(-40) } }));
        await SwitchOn();

        Assert.Equal(["https://x.com/someone", "https://x.com/quiet", "https://x.com/dormant"], (await NitterReader.ChannelsAsync(_world.Store, _world.Clock)).Select(c => c.Address));
    }

    [Fact]
    public async Task A_post_becomes_an_item_that_leads_to_x_or_to_the_page_it_links()
    {
        await Follow(); await SwitchOn();
        _world.Web.Serve(One, Feed(("1", "Just words. And more.", "<p>Just words. And more.</p>"), ("2", "See this", "<p>See <a href=\"https://example.com/a\">this</a></p>"),
            ("3", "About a post", "<p>About <a href=\"https://one.example/other/status/9#m\">a post</a></p>")));
        await Collect();

        var items = (await _world.Items()).ToDictionary(i => i.Title, i => (i.Link, i.PostLink));
        Assert.Equal(("https://x.com/someone/status/1", "https://x.com/someone/status/1"), items["Just words."]);
        Assert.Equal(("https://example.com/a", "https://x.com/someone/status/2"), items["See this"]);
        Assert.Equal("https://x.com/someone/status/3", items["About a post"].Link);
    }

    [Fact]
    public async Task Reposts_and_replies_are_skipped()
    {
        await Follow(); await SwitchOn();
        _world.Web.Serve(One, Feed(("1", "Mine.", "Mine."), ("2", "RT by @someone: Theirs", "Theirs"), ("3", "R to @other: Yes", "Yes")));
        await Collect();
        Assert.Equal(["Mine."], (await _world.Items()).Select(i => i.Title));
    }

    [Fact]
    public async Task The_next_instance_is_tried_when_one_fails()
    {
        await Follow(); await SwitchOn();
        _world.Web.Fail(One, "The site refused the request (403).").Serve(Two, Feed(("1", "Mine.", "Mine.")));
        await Collect();
        Assert.Single(await _world.Items());
    }

    [Fact]
    public async Task The_same_post_from_another_instance_is_the_same_item()
    {
        await Follow(); await SwitchOn();
        _world.Web.Serve(One, Feed(("1", "Mine.", "Mine.")));
        await Collect();
        _world.Clock.Advance(TimeSpan.FromHours(13));
        _world.Web.Fail(One, "no").Serve(Two, Feed(("1", "Mine.", "Mine.")).Replace("one.example", "two.example"));
        await Collect();
        Assert.Single(await _world.Items());
    }

    [Theory]
    [InlineData("<!doctype html><html><title>Making sure you're not a bot!</title></html>")]
    [InlineData("")]
    [InlineData("<rss><channel><item><title>RSS reader not yet whitelisted!</title><description>x</description></item></channel></rss>")]
    public async Task A_bot_check_instead_of_a_feed_counts_as_a_failure(string body)
    {
        await Follow(); await SwitchOn();
        _world.Web.Serve(One, body, "text/html").Serve(Two, Feed(("1", "Mine.", "Mine.")));
        await Collect();
        Assert.Equal(["Mine."], (await _world.Items()).Select(i => i.Title));
        Assert.Contains("one.example", (await _world.Store.ReadAsync<NitterState>(Documents.Nitter))!.Value.SkipUntil.Keys);
    }

    [Fact]
    public async Task A_failing_instance_is_skipped_for_a_day()
    {
        await Follow(); await SwitchOn();
        _world.Web.Fail(One, "The site refused the request (403).").Serve(Two, Feed(("1", "Mine.", "Mine.")));
        await Collect();
        _world.Clock.Advance(TimeSpan.FromHours(13));
        await Collect();
        Assert.Equal(1, _world.Web.Requests.Count(r => r.Address.Host == "one.example"));

        _world.Clock.Advance(TimeSpan.FromHours(13));
        await Collect();
        Assert.Equal(2, _world.Web.Requests.Count(r => r.Address.Host == "one.example"));
    }

    [Fact]
    public async Task When_every_instance_fails_nothing_else_is_affected()
    {
        await Follow(); await SwitchOn();
        _world.Web.Fail(One, "no").Fail(Two, "no");
        var summary = await Collect();
        Assert.Equal((1, 1), (summary.Channels, summary.Failed));
    }

    [Fact]
    public async Task With_every_instance_skipped_no_request_is_made()
    {
        await Follow(); await Follow("other"); await SwitchOn();
        await Collect();
        // "someone" made both instances fail (nothing is served), so "other" found none to ask.
        Assert.Equal(2, _world.Web.Requests.Count);
    }

    [Fact]
    public async Task Each_person_is_read_at_most_twice_a_day()
    {
        await Follow(); await SwitchOn();
        _world.Web.Serve(One, Feed(("1", "Mine.", "Mine.")));
        for (var i = 0; i < 12; i++) { await Collect(); _world.Clock.Advance(TimeSpan.FromHours(2)); }
        Assert.Equal(2, _world.Web.Requests.Count);
    }

    [Fact]
    public async Task There_is_a_second_between_any_two_requests()
    {
        await Follow(); await Follow("b"); await Follow("c"); await SwitchOn(true, "one.example");
        foreach (var h in new[] { "someone", "b", "c" }) _world.Web.Serve($"https://one.example/{h}/rss", Feed(("1", "Mine.", "Mine.")));
        var waits = new List<TimeSpan>();
        var reader = Reader(t => { lock (waits) waits.Add(t); return Task.CompletedTask; });
        await new CollectionRun(_world.Store, [reader], _world.Clock, await NitterReader.ChannelsAsync(_world.Store, _world.Clock)).RunAsync();

        Assert.Equal(3, waits.Count);
        Assert.All(waits, w => Assert.Equal(TimeSpan.FromSeconds(1), w));
    }

    [Theory]
    [InlineData("../../etc")]
    [InlineData("a/b")]
    [InlineData("a?b")]
    [InlineData("")]
    public async Task A_handle_that_is_not_one_is_never_put_into_an_address(string handle)
    {
        await _world.Store.UpdateAsync<PeopleList>(Documents.People, _ => new PeopleList([new Person("p", "x", handle)]));
        await SwitchOn();
        Assert.Empty(await NitterReader.ChannelsAsync(_world.Store, _world.Clock));
    }

    public void Dispose() => _world.Dispose();
}
