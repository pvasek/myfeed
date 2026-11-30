using System.Net;
using System.Text;
using YourFeed.Core.Fetching;

namespace YourFeed.Tests.Collecting;

public sealed class CollectorTests : IDisposable
{
    private const string Feed = "https://example.com/feed.xml";
    private readonly CollectingWorld _world = new();

    [Fact]
    public async Task A_run_stores_the_items_of_an_rss_feed()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));

        await _world.Collect();

        var item = Assert.Single(await _world.Items());
        Assert.Equal("First", item.Title);
        Assert.Equal("https://example.com/1", item.Link);
        Assert.Equal("About First", item.Excerpt);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero), item.Published);
    }

    public void Dispose() => _world.Dispose();

    [Fact]
    public async Task A_run_stores_the_items_of_an_atom_feed()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, """
            <feed xmlns="http://www.w3.org/2005/Atom"><title>Example</title>
            <entry><id>urn:1</id><title>First</title><link rel="self" href="https://example.com/self"/><link rel="alternate" href="https://example.com/1"/>
            <published>2026-11-27T10:00:00Z</published><updated>2026-11-28T10:00:00Z</updated><summary>About First</summary></entry></feed>
            """);

        await _world.Collect();

        var item = Assert.Single(await _world.Items());
        Assert.Equal(("First", "https://example.com/1", "About First"), (item.Title, item.Link, item.Excerpt));
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero), item.Published);
    }

    [Fact]
    public async Task A_second_run_over_the_same_feed_adds_nothing()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));

        Assert.Equal(1, (await _world.Collect()).NewItems);
        Assert.Equal(0, (await _world.Collect()).NewItems);
        Assert.Single(await _world.Items());
    }

    [Fact]
    public async Task Titles_and_excerpts_become_plain_text()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, Feeds.Rss(("1", "&lt;b&gt;Bold&lt;/b&gt; &amp;amp; &lt;script&gt;alert(1)&lt;/script&gt;plain", "Fri, 27 Nov 2026 10:00:00 GMT")));

        await _world.Collect();

        var item = Assert.Single(await _world.Items());
        Assert.Equal("Bold & plain", item.Title);
        Assert.Equal("About Bold & plain", item.Excerpt);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("ftp://example.com/1")]
    [InlineData("file:///etc/passwd")]
    public async Task Links_that_are_not_web_links_are_dropped(string link)
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")).Replace("https://example.com/1", link));

        await _world.Collect();

        Assert.Null(Assert.Single(await _world.Items()).Link);
    }

    [Fact]
    public async Task Validators_are_kept_and_sent_with_the_next_request()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, r => r.ETag == "\"v1\"" && r.LastModified == "yesterday"
            ? new SourceResponse(HttpStatusCode.NotModified, [], null, r.Address)
            : new SourceResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT"))), null, r.Address, "\"v1\"", "yesterday"));
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));

        var second = await _world.Collect();

        Assert.Equal("\"v1\"", _world.Web.Requests[^1].ETag);
        Assert.Equal(0, second.NewItems);
        Assert.Single(await _world.Items());
    }

    [Fact]
    public async Task Validators_are_not_kept_when_a_run_dies_before_everything_is_stored()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, r => new SourceResponse(HttpStatusCode.OK, Encoding.UTF8.GetBytes(Feeds.Rss()), null, r.Address, "\"v1\""));
        var real = _world.Store;
        _world.Store = new CrashingStore(real) { CrashOn = "index/seen/" };
        await Assert.ThrowsAsync<CrashException>(() => _world.Collect());
        _world.Store = real;

        await _world.Collect();

        Assert.Null(_world.Web.Requests[^1].ETag);
    }

    [Fact]
    public async Task A_site_that_asks_to_wait_is_left_alone_until_then()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, _ => throw new FetchException("The site asked for fewer requests (429).") { RetryAfter = TimeSpan.FromHours(3) });
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        await _world.Collect();
        Assert.Single(_world.Web.Requests);

        _world.Clock.Advance(TimeSpan.FromHours(2));
        await _world.Collect();
        Assert.Equal(2, _world.Web.Requests.Count);
    }

    [Fact]
    public async Task A_request_to_wait_longer_than_a_week_is_shortened()
    {
        await _world.Follow(Feed);
        _world.Web.Serve(Feed, _ => throw new FetchException("no") { RetryAfter = TimeSpan.FromDays(3650) });
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromDays(7.1));
        await _world.Collect();

        Assert.Equal(2, _world.Web.Requests.Count);
    }
}
