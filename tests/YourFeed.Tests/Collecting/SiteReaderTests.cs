using System.Net;
using System.Text;
using System.Text.Json;
using YourFeed.Channels.Sites;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Storage;
using YourFeed.Tests.Editing;

namespace YourFeed.Tests.Collecting;

public sealed class SiteReaderTests : IDisposable
{
    private const string Site = "https://example.com/news";
    private readonly EditingWorld _world = new();
    private readonly FakeWeb _web = new();

    private SiteReader Reader => new(_web, _world.Steps);
    private readonly Channel _channel = new("s", ChannelKind.Site, Site, "Example");

    private static string Posts(params string[] names) => "<main>" + string.Concat(names.Select(n => $"<article><a href=\"/news/{n}\">The title of the post {n}</a></article>")) + "</main>";

    private static string Page(string body) => $"<html><body><nav><a href=\"/news/about-the-company-page\">About the company and people</a></nav>{body}<footer><a href=\"/news/privacy-and-terms\">Privacy policy and the terms</a></footer></body></html>";

    private async Task<IReadOnlyList<Entry>> Read(string body)
    {
        _web.Serve(Site, Page(body), "text/html");
        return (await Reader.FetchAsync(_channel, new FetchCursor())).Entries;
    }

    [Fact]
    public async Task Links_that_look_like_posts_become_entries()
    {
        var entries = await Read(Posts("one", "two", "three"));
        Assert.Equal(["The title of the post one", "The title of the post two", "The title of the post three"], entries.Select(e => e.Title));
        Assert.Equal("https://example.com/news/one", entries[0].Link);
        Assert.All(entries, e => Assert.Null(e.Published));
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task Navigation_footer_other_sites_and_the_page_itself_are_not_posts()
    {
        var entries = await Read(Posts("one", "two", "three") + """
            <a href="https://other.example/news/x">An article on another site</a> <a href="/news">All of the news there is</a>
            <a href="#top">Back to the top of this page</a> <a href="mailto:a@example.com">Write us a long email here</a> <a href="/news/four">Short</a>
            <a href="/login">Sign in to your account here</a> <a href="/news/page/2">Older posts on the next page</a> <a href="/news/tag/ai">All the posts about a topic</a>
            """);
        Assert.Equal(3, entries.Count);
    }

    [Fact]
    public async Task A_link_twice_on_the_page_is_one_entry_under_its_longest_text()
    {
        var entries = await Read(Posts("one", "two", "three") + "<a href=\"/news/one?utm_source=x\">The title of the post one, in full length</a>");
        Assert.Equal(3, entries.Count);
        Assert.Equal("The title of the post one, in full length", entries[0].Title);
    }

    [Fact]
    public async Task A_heading_inside_the_link_is_the_title() =>
        Assert.Equal("The real title of this post", (await Read(Posts("a1", "a2") + "<a href=\"/news/x\"><span>12 Nov 2026</span><h3>The real title of this post</h3><p>Some text about it that goes on.</p></a>"))
            .Single(e => e.Link == "https://example.com/news/x").Title);

    [Fact]
    public async Task When_the_layout_is_unclear_Haiku_chooses_among_the_pages_links()
    {
        _world.Claude.On(Step.Site, data => new { posts = data.GetProperty("links").EnumerateArray().Where(l => l.GetProperty("text").GetString()!.StartsWith("Post")).Select(l => l.GetProperty("id").GetInt32()) });
        var entries = await Read("<a href=\"/p/1\">Post number one is here</a><a href=\"/p/2\">Post number two is here</a><a href=\"/careers/jobs\">Careers at this company</a>");

        Assert.Equal(["https://example.com/p/1", "https://example.com/p/2"], entries.Select(e => e.Link));
        Assert.Equal("claude-haiku-5-5", _world.Claude.Calls.Single().Model);
    }

    [Fact]
    public async Task A_link_that_is_not_on_the_page_is_never_taken()
    {
        _world.Claude.On(Step.Site, _ => (object)new { posts = new[] { 1, 1, 0, -1, 3, 99 } });
        Assert.Single(await Read("<a href=\"/p/1\">Post number one is here</a><a href=\"/p/2\">Post number two is here</a>"));
    }

    [Fact]
    public async Task The_page_itself_is_never_offered_as_a_post()
    {
        _world.Claude.On(Step.Site, data => new { posts = data.GetProperty("links").EnumerateArray().Select(l => l.GetProperty("id").GetInt32()) });
        Assert.Equal(["https://example.com/p/1"], (await Read("<a href=\"/p/1\">Post number one is here</a><a href=\"/news?utm_source=menu\">All of the news there is</a>")).Select(e => e.Link));
    }

    [Fact]
    public async Task When_Haiku_cannot_help_it_is_a_failure_and_not_an_empty_page()
    {
        _world.Claude.On(Step.Site, _ => throw new ClaudeFailedException("500"));
        await Assert.ThrowsAsync<FetchException>(() => Read("<a href=\"/p/1\">Post number one is here</a>"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<p>No links at all</p>")]
    public async Task A_page_without_links_is_a_failure(string body) => await Assert.ThrowsAsync<FetchException>(() => Read(body));

    [Theory]
    [InlineData("User-agent: *\nDisallow: /news", false)]
    [InlineData("User-agent: *\nDisallow: /", false)]
    [InlineData("User-agent: *\nDisallow: /private", true)]
    [InlineData("User-agent: *\nDisallow:", true)]
    [InlineData("User-agent: OtherBot\nDisallow: /", true)]
    [InlineData("User-agent: *\nDisallow: /\nAllow: /news", true)]
    [InlineData("User-agent: OtherBot\nUser-agent: *\nDisallow: /news # comment", false)]
    [InlineData("User-agent: *\nDisallow: /private\n\nUser-agent: OtherBot\nDisallow: /", true)]
    [InlineData("User-agent: OtherBot\nDisallow: /\n\nUser-agent: *\nDisallow: /news", false)]
    [InlineData("User-agent: *\nDisallow: /*/secret", true)]
    [InlineData("User-agent: *\nDisallow: /ne*", false)]
    public async Task The_sites_rules_for_robots_are_respected(string rules, bool allowed)
    {
        _web.Serve("https://example.com/robots.txt", rules, "text/plain");
        if (allowed) Assert.Equal(3, (await Read(Posts("one", "two", "three"))).Count);
        else
        {
            Assert.Contains("robots", (await Assert.ThrowsAsync<FetchException>(() => Read(Posts("one", "two", "three")))).Message);
            Assert.DoesNotContain(_web.Requests, r => r.Address.ToString() == Site);
        }
    }

    [Fact]
    public async Task The_first_fetch_marks_everything_as_seen_and_later_links_become_items()
    {
        await _world.Store.TryCreateAsync(Documents.Channels, new ChannelList([_channel]));
        Task<RunSummary> Collect() => new CollectionRun(_world.Store, [Reader], _world.Clock).RunAsync();
        _web.Serve(Site, Page(Posts("one", "two", "three")), "text/html");
        Assert.Equal(0, (await Collect()).NewItems);

        _world.Clock.Advance(TimeSpan.FromDays(1));
        _web.Serve(Site, Page(Posts("new", "one", "two", "three")), "text/html");
        Assert.Equal(1, (await Collect()).NewItems);

        var item = (await new ItemLog(_world.Store).ReadAsync(DateOnly.MinValue, DateOnly.MaxValue)).Single();
        Assert.Equal(("The title of the post new", _world.Now), (item.Title, item.Published));
    }

    [Fact]
    public async Task A_site_is_read_once_a_day()
    {
        await _world.Store.TryCreateAsync(Documents.Channels, new ChannelList([_channel]));
        _web.Serve(Site, Page(Posts("one", "two", "three")), "text/html");
        for (var i = 0; i < 24; i++)
        {
            await new CollectionRun(_world.Store, [Reader], _world.Clock).RunAsync();
            _world.Clock.Advance(TimeSpan.FromHours(2));
        }
        Assert.Equal(2, _web.Requests.Count(r => r.Address.ToString() == Site));
    }

    [Fact]
    public async Task A_change_of_layout_does_not_flood()
    {
        await _world.Store.TryCreateAsync(Documents.Channels, new ChannelList([_channel]));
        Task<RunSummary> Collect() => new CollectionRun(_world.Store, [Reader], _world.Clock).RunAsync();
        _web.Serve(Site, Page(Posts("one", "two", "three")), "text/html");
        await Collect();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        _web.Serve(Site, Page(Posts([.. Enumerable.Range(0, 30).Select(i => "moved-" + i)])), "text/html");

        Assert.Equal(0, (await Collect()).NewItems);
        _world.Clock.Advance(TimeSpan.FromDays(1));
        _web.Serve(Site, Page(Posts([.. Enumerable.Range(0, 30).Select(i => "moved-" + i), "really-new"])), "text/html");
        Assert.Equal(1, (await Collect()).NewItems);
    }

    public void Dispose() => _world.Dispose();
}
