using System.Text.Json;
using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Collecting;
using MyFeed.Core.Editing;
using MyFeed.Core.Reading;
using MyFeed.Core.Sources;
using MyFeed.Storage;

namespace MyFeed.Tests.Editing;

/// <summary>Cross-posts, coverage by person, and digest mentions.</summary>
public sealed class PeopleInEditionsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 4, 0, 0, TimeSpan.Zero);
    private readonly EditingWorld _world = new();

    private static Item Post(string id, string text, string channel, int hoursAgo = 0, string? link = null) =>
        new(id, channel, text, link ?? $"https://net.example/{channel}/{id}", text, Now.AddHours(-hoursAgo), Now) { IsPost = true, PostLink = $"https://net.example/{channel}/{id}" };

    private static string Shape(IReadOnlyCollection<Item> items) => string.Join(" | ", Joining.Join(items, LinkIndex.Empty, c => c.StartsWith("ann") ? "ann" : c).Items
        .Select(j => string.Join("+", j.All.Select(i => i.Id))));

    private const string Text = "We have just released version 4 of the thing, with streaming";

    [Theory]
    [InlineData(Text, Text)]
    [InlineData(Text, "We have just released version 4 of the thing, with streaming! https://example.com/x")]
    [InlineData(Text + " and a great deal more besides", "We have just released version 4 of the thing, with streaming and…")]
    public void The_same_text_by_one_person_on_two_networks_is_one_entry(string one, string other) =>
        Assert.Equal("1+2", Shape([Post("1", one, "ann-bluesky", 2), Post("2", other, "ann-mastodon", 1)]));

    [Fact]
    public void The_same_text_by_two_people_is_two_entries() => Assert.Equal("1 | 2", Shape([Post("1", Text, "ann-bluesky", 2), Post("2", Text, "bob", 1)]));

    [Fact]
    public void The_same_text_days_apart_is_two_entries() => Assert.Equal("1 | 2", Shape([Post("1", Text, "ann-bluesky", 30), Post("2", Text, "ann-mastodon", 1)]));

    [Fact]
    public void Short_texts_are_never_taken_for_the_same() => Assert.Equal("1 | 2", Shape([Post("1", "Good morning!", "ann-bluesky", 2), Post("2", "Good morning!", "ann-mastodon", 1)]));

    [Fact]
    public void Different_texts_stay_apart() =>
        Assert.Equal("1 | 2", Shape([Post("1", "We have just released version 4 of the thing", "ann-bluesky", 2), Post("2", "We have just released version 5 of the thing", "ann-mastodon", 1)]));

    [Fact]
    public void An_article_with_the_same_words_is_not_a_cross_post() =>
        Assert.Equal("1 | 2", Shape([Post("1", Text, "ann-bluesky", 2), new Item("2", "ann-blog", Text, "https://ann.example/post", Text, Now, Now)]));

    // ---- Coverage

    private async Task Edition(params Item[] items)
    {
        await new ItemLog(_world.Store).AppendAsync(items, _world.Now);
        await new VerdictLog(_world.Store).AppendAsync([.. items.Select(i => new Verdict(i.Id, true, "", [], ItemKind.Article, false))], DateOnly.FromDateTime(_world.Now.UtcDateTime));
        await Build();
    }

    private Task Build() => new EditionStage(_world.Store, _world.Steps, _world.Clock, new LocalTime("UTC")).RunAsync();

    private async Task<Edition> Latest()
    {
        var name = (await _world.Store.ListAsync(Documents.EditionsFolder))[^1];
        return (await _world.Store.ReadAsync<Edition>(name))!.Value;
    }

    private static Item Article(string id, string channel, string link, int minutesAgo = 0) => new(id, channel, "Title " + id, link, "", Now.AddMinutes(-minutesAgo), Now);

    [Fact]
    public async Task Coverage_counts_people_and_not_channels()
    {
        await _world.Store.TryCreateAsync(Documents.Channels, new ChannelList([
            new Channel("a1", ChannelKind.Feed, "https://a1.example", "A1") { PersonId = "ann" }, new Channel("a2", ChannelKind.Feed, "https://a2.example", "A2") { PersonId = "ann" },
            new Channel("b", ChannelKind.Feed, "https://b.example", "B") { PersonId = "bob" }, new Channel("c", ChannelKind.Feed, "https://c.example", "C")]));
        await Edition(
            Article("x1", "a1", "https://x.example/x"), Article("x2", "a2", "https://x.example/x"),
            Article("y1", "b", "https://x.example/y", 10), Article("y2", "c", "https://x.example/y", 10));

        Assert.Equal(["y1", "x1"], (await Latest()).Tiles.Select(t => t.Items[0]));
        var items = JsonDocument.Parse(_world.Claude.CallsTo(Step.Edition)[0].Data).RootElement.GetProperty("items");
        Assert.Equal([2, 1], items.EnumerateArray().Select(i => i.GetProperty("coverage").GetInt32()));
    }

    [Fact]
    public async Task The_same_article_in_two_feeds_is_one_source_and_one_post()
    {
        await Edition(
            Article("t1", "a", "https://x.example/talk") with { Title = "The very same article" }, Article("t2", "b", "https://www.x.example/talk/") with { Title = "The very same article" },
            Article("y1", "c", "https://x.example/y", 10), Article("y2", "d", "https://x.example/y", 10));

        var tiles = (await Latest()).Tiles;
        Assert.Equal(["y1 y2", "t1 t2"], tiles.Select(t => string.Join(" ", t.Items)));
        Assert.Equal([2, 1], tiles.Select(t => t.Posts));
        var story = (await _world.Store.ReadAsync<Story>(Documents.Story(tiles[1].StoryId)))!.Value;
        Assert.Equal(["t1"], story.Sources.Select(s => s.ItemId));
    }

    [Fact]
    public async Task The_same_article_that_comes_later_from_another_feed_adds_no_post()
    {
        await Edition(Article("t1", "a", "https://x.example/talk") with { Title = "The very same article" });
        _world.Clock.Advance(TimeSpan.FromHours(9));
        await new ItemLog(_world.Store).AppendAsync([Article("t2", "b", "https://x.example/talk") with { Title = "The very same article", Collected = _world.Now }], _world.Now);
        await new VerdictLog(_world.Store).AppendAsync([new Verdict("t2", true, "", [], ItemKind.Article, false)], DateOnly.FromDateTime(_world.Now.UtcDateTime));
        await Build();

        Assert.Single(await _world.Store.ListAsync(Documents.EditionsFolder));
        var placed = (await _world.Store.ReadAsync<PlacedItems>(Documents.Placed))!.Value.Items;
        Assert.Equal(placed["t1"].StoryId, placed["t2"].StoryId);
        Assert.Equal(placed["t1"].At, placed["t2"].Since); // so it is read when the first one is
    }

    [Fact]
    public async Task A_repeat_is_placed_quietly_and_a_post_that_only_links_to_a_story_is_left_out()
    {
        await Edition(Article("t1", "a", "https://x.example/talk") with { Title = "The very same article" }, Article("u1", "a", "https://x.example/other", 5) with { Title = "Another good article" });
        var first = (await Latest()).Tiles.ToDictionary(t => t.Items.Single(), t => t.StoryId);
        _world.Clock.Advance(TimeSpan.FromHours(9));
        Item[] later =
        [
            Article("t2", "b", "https://x.example/talk") with { Title = "The very same article", Collected = _world.Now },
            Article("u2", "b", "https://x.example/other") with { Title = "Another good article", Collected = _world.Now },
            Post("p", "Everyone should read this one", "ann", link: "https://x.example/other") with { Collected = _world.Now },
        ];
        await new ItemLog(_world.Store).AppendAsync(later, _world.Now);
        await new VerdictLog(_world.Store).AppendAsync([.. later.Select(i => new Verdict(i.Id, true, "", [], ItemKind.Article, false))], DateOnly.FromDateTime(_world.Now.UtcDateTime));
        await Build();

        Assert.Empty((await Latest()).Tiles);
        Assert.Equal([("p", "repeat"), ("u2", "repeat")], (await Latest()).LeftOut.Select(i => (i.ItemId, i.Category)).Order());
        Assert.Equal(["u1"], (await _world.Store.ReadAsync<Story>(Documents.Story(first["u1"])))!.Value.Sources.Select(s => s.ItemId));
        Assert.Equal(first["t1"], (await _world.Store.ReadAsync<PlacedItems>(Documents.Placed))!.Value.Items["t2"].StoryId);
    }

    // ---- Digests

    private Task Digest(string id, params string[] links) => _world.Store.TryCreateAsync(Documents.Digest(_world.Now, id), new DigestIssue(links, []));

    [Fact]
    public void Links_and_people_are_read_from_an_issue()
    {
        var issue = DigestIssue.Read("""
            <p><a href="https://x.com/someone/status/1">someone</a> and <a href="https://twitter.com/Other">other</a> on <a href="https://example.com/a?utm_source=d">a thing</a>,
            <a href="https://example.com/a">again</a>, <a href="https://digest.example/archive">archive</a>, <a href="https://x.com/i/lists/1">a list</a>, <a href="https://www.reddit.com/r/x">r</a></p>
            """, new Uri("https://digest.example/issue"));
        Assert.Equal(["https://example.com/a"], issue.Links.Select(l => "https://" + l));
        Assert.Equal(["someone", "other"], issue.Handles);
    }

    [Fact]
    public async Task A_digest_channel_stores_what_its_issues_mention_and_the_issue_is_an_item()
    {
        using var world = new Collecting.CollectingWorld();
        const string feed = "https://digest.example/feed";
        var channel = await world.Follow(feed);
        await world.Store.UpdateAsync<ChannelList>(Documents.Channels, l => new ChannelList([.. l!.Channels.Select(c => c with { IsDigest = true })]));
        world.Web.Serve(feed, "<rss xmlns:content='http://purl.org/rss/1.0/modules/content/'><channel><item><guid>1</guid><title>Issue 1</title><link>https://digest.example/1</link><pubDate>Fri, 27 Nov 2026 10:00:00 GMT</pubDate><content:encoded><![CDATA[<a href='https://example.com/a'>x</a>]]></content:encoded></item></channel></rss>");
        await world.Collect();

        Assert.Single(await world.Items());
        var name = Assert.Single(await world.Store.ListAsync(Documents.DigestsFolder));
        Assert.Equal(["example.com/a"], (await world.Store.ReadAsync<DigestIssue>(name))!.Value.Links);
        _ = channel;
    }

    [Fact]
    public async Task A_mention_raises_the_story_with_the_same_link_and_creates_no_item()
    {
        await Digest("d1", "x.example/mentioned", "x.example/nobody");
        await Edition(Article("plain", "a", "https://x.example/plain"), Article("mentioned", "b", "https://www.x.example/mentioned?utm_source=y", 30));

        Assert.Equal(["mentioned", "plain"], (await Latest()).Tiles.Select(t => t.Items.Single()));
        var items = JsonDocument.Parse(_world.Claude.CallsTo(Step.Edition)[0].Data).RootElement.GetProperty("items");
        Assert.Equal([1, 0], items.EnumerateArray().Select(i => i.GetProperty("digests").GetInt32()));
    }

    [Fact]
    public async Task One_issue_counts_once_however_often_it_links()
    {
        await Digest("d1", "x.example/a", "x.example/a");
        await Edition(Article("a", "a", "https://x.example/a"));
        Assert.Equal(1, JsonDocument.Parse(_world.Claude.CallsTo(Step.Edition)[0].Data).RootElement.GetProperty("items")[0].GetProperty("digests").GetInt32());
    }

    [Fact]
    public async Task A_digest_that_comes_after_the_story_raises_it_on_the_front_page()
    {
        await Edition(Article("a", "a", "https://x.example/a"), Article("b", "b", "https://x.example/b", 5), Article("c", "c", "https://x.example/c", 10));
        var before = (await Latest()).Tiles.ToDictionary(t => t.Items.Single(), t => t.StoryId);
        await Digest("d1", "x.example/c");
        await Build();

        var front = await new ReadingDesk(_world.Store, _world.Clock, new LocalTime("UTC")).FrontAsync();
        Assert.Equal([before["c"], before["a"], before["b"]], front.Tiles.Select(t => t.Tile.StoryId));
    }

    [Fact]
    public async Task Old_digests_no_longer_count()
    {
        await Digest("d1", "x.example/a");
        _world.Clock.Advance(TimeSpan.FromDays(8));
        await Edition(Article("a", "a", "https://x.example/a"));
        Assert.Equal(0, JsonDocument.Parse(_world.Claude.CallsTo(Step.Edition)[0].Data).RootElement.GetProperty("items")[0].GetProperty("digests").GetInt32());
    }

    public void Dispose() => _world.Dispose();
}
