using YourFeed.Channels.Sources;
using YourFeed.Core;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;
using YourFeed.Tests.Collecting;

namespace YourFeed.Tests.Sources;

/// <summary>Adding, previewing and removing feeds.</summary>
public sealed class SourcesTests : IDisposable
{
    private readonly CollectingWorld _world = new();
    private const string Feed = "https://example.com/feed.xml";

    private SourcesDesk Desk => new(_world.Store, _world.Clock);
    private Task<Preview> Preview(string address) => new FeedFinder(_world.Web, _world.Store).PreviewAsync(address);

    private static string Rss(string title = "Example") => Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT"), ("2", "Second", "Thu, 26 Nov 2026 10:00:00 GMT")).Replace("<title>Example</title>", $"<title>{title}</title>");

    private FakeWeb Page(string address, string html) => _world.Web.Serve(address, html, "text/html");

    private async Task<IReadOnlyList<Channel>> Channels() => (await _world.Store.ReadAsync<ChannelList>(Documents.Channels))?.Value.Channels ?? [];

    [Fact]
    public async Task A_feed_address_is_previewed_with_its_title_and_latest_posts()
    {
        _world.Web.Serve(Feed, Rss("The blog"));
        var feed = Assert.Single((await Preview(Feed)).Feeds);
        Assert.Equal(("The blog", Feed, false), (feed.Title, feed.Address, feed.IsFollowed));
        Assert.Equal(["First", "Second"], feed.Latest.Select(e => e.Title));
    }

    [Theory]
    [InlineData("application/rss+xml")]
    [InlineData("application/atom+xml")]
    [InlineData("application/feed+json")]
    public async Task The_feed_of_a_site_is_found_through_its_page(string type)
    {
        Page("https://example.com/", $"<html><head><link rel=\"alternate\" type=\"{type}\" href=\"/feed.xml\"></head></html>");
        _world.Web.Serve(Feed, Rss());
        Assert.Equal(Feed, Assert.Single((await Preview("https://example.com/")).Feeds).Address);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("  https://example.com  ")]
    [InlineData("http://example.com")]
    public async Task An_address_may_be_written_loosely(string typed)
    {
        Page("https://example.com/", "<link rel=alternate type='application/rss+xml' href='https://example.com/feed.xml'>");
        Page("http://example.com/", "<link rel=alternate type='application/rss+xml' href='https://example.com/feed.xml'>");
        _world.Web.Serve(Feed, Rss());
        Assert.Single((await Preview(typed)).Feeds);
    }

    [Theory]
    [InlineData("https://example.com/feed")]
    [InlineData("https://example.com/rss.xml")]
    [InlineData("https://example.com/atom.xml")]
    [InlineData("https://example.com/index.xml")]
    public async Task Without_a_hint_the_usual_places_are_tried(string place)
    {
        Page("https://example.com/", "<html></html>");
        _world.Web.Serve(place, Rss());
        Assert.Equal(place, Assert.Single((await Preview("https://example.com/")).Feeds).Address);
    }

    [Fact]
    public async Task Several_feeds_of_a_site_are_offered_and_broken_ones_are_not()
    {
        Page("https://example.com/", "<link rel=alternate type='application/rss+xml' href='/feed.xml'><link rel=alternate type='application/rss+xml' href='/two.xml'><link rel=alternate type='application/rss+xml' href='/broken.xml'>");
        _world.Web.Serve(Feed, Rss("One")).Serve("https://example.com/two.xml", Rss("Two"));
        Assert.Equal(["One", "Two"], (await Preview("https://example.com/")).Feeds.Select(f => f.Title));
    }

    [Fact]
    public async Task A_feed_that_is_already_followed_is_recognised_however_it_is_written()
    {
        await Desk.AddAsync(new NewChannel(ChannelKind.Feed, "https://www.example.com/feed.xml/", "Mine"));
        _world.Web.Serve(Feed, Rss());
        Assert.True(Assert.Single((await Preview(Feed)).Feeds).IsFollowed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not an address")]
    [InlineData("ftp://example.com")]
    [InlineData("javascript:alert(1)")]
    public async Task What_is_not_a_web_address_is_explained(string typed)
    {
        Assert.Contains("web address", (await Assert.ThrowsAsync<FetchException>(() => Preview(typed))).Message);
        Assert.Empty(_world.Web.Requests);
    }

    [Fact]
    public async Task An_address_that_cannot_be_read_gives_the_reason()
    {
        _world.Web.Fail("https://example.com/", "The site refused the request (403).");
        Assert.Contains("403", (await Assert.ThrowsAsync<FetchException>(() => Preview("https://example.com/"))).Message);
    }

    [Fact]
    public async Task A_site_without_a_feed_has_none()
    {
        Page("https://example.com/", "<html></html>");
        Assert.Empty((await Preview("https://example.com/")).Feeds);
    }

    [Fact]
    public async Task An_added_feed_is_collected_by_the_next_run()
    {
        _world.Web.Serve(Feed, Rss());
        Assert.True(await Desk.AddAsync(new NewChannel(ChannelKind.Feed, Feed, "The blog")));
        await _world.Collect();
        Assert.Equal(2, (await _world.Items()).Count);
    }

    [Fact]
    public async Task Adding_what_is_already_followed_adds_nothing()
    {
        await Desk.AddAsync(new NewChannel(ChannelKind.Feed, Feed, "One"));
        Assert.False(await Desk.AddAsync(new NewChannel(ChannelKind.Feed, "http://example.com/feed.xml", "Two")));
        Assert.Equal("One", Assert.Single(await Channels()).Title);
    }

    [Theory]
    [InlineData("ftp://example.com/feed")]
    [InlineData("nonsense")]
    public async Task What_is_not_a_web_address_cannot_be_added(string address)
    {
        Assert.False(await Desk.AddAsync(new NewChannel(ChannelKind.Feed, address, "x")));
        Assert.Empty(await Channels());
    }

    [Fact]
    public async Task A_removed_source_is_no_longer_collected_and_its_items_stay()
    {
        _world.Web.Serve(Feed, Rss());
        await Desk.AddAsync(new NewChannel(ChannelKind.Feed, Feed, "The blog"));
        await _world.Collect();
        _world.Web.Requests.Clear();

        await Desk.RemoveAsync((await Channels()).Single().Id);
        await _world.Collect();

        Assert.Empty(_world.Web.Requests);
        Assert.Equal(2, (await _world.Items()).Count);
    }

    [Fact]
    public async Task The_name_of_a_removed_source_is_still_known()
    {
        await Desk.AddAsync(new NewChannel(ChannelKind.Feed, Feed, "The blog"));
        await Desk.RemoveAsync((await Channels()).Single().Id);
        Assert.Equal(("The blog", ChannelState.Removed), ((await Channels()).Single().Title, (await Channels()).Single().State));
    }

    [Fact]
    public async Task A_removed_source_can_be_added_again_and_brings_nothing_old()
    {
        _world.Web.Serve(Feed, Rss());
        await Desk.AddAsync(new NewChannel(ChannelKind.Feed, Feed, "The blog"));
        await _world.Collect();
        await Desk.RemoveAsync((await Channels()).Single().Id);
        Assert.False((await Preview(Feed)).Feeds.Single().IsFollowed);

        Assert.True(await Desk.AddAsync(new NewChannel(ChannelKind.Feed, Feed, "The blog")));
        Assert.Equal(0, (await _world.Collect()).NewItems);
        Assert.Single(await Channels());
    }

    [Fact]
    public async Task A_source_can_be_renamed_and_an_empty_name_is_refused()
    {
        await Desk.AddAsync(new NewChannel(ChannelKind.Feed, Feed, "A very long name - Register to upgrade!"));
        var id = (await Channels()).Single().Id;
        Assert.True(await Desk.RenameAsync(id, " Example "));
        Assert.False(await Desk.RenameAsync(id, "  "));
        Assert.False(await Desk.RenameAsync("nothing", "x"));
        Assert.Equal("Example", (await Channels()).Single().Title);
    }

    [Fact]
    public async Task Two_devices_adding_at_once_both_succeed()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Desk.AddAsync(new NewChannel(ChannelKind.Feed, $"https://example.com/{i}", "x"))));
        Assert.Equal(8, (await Channels()).Count);
    }

    public void Dispose() => _world.Dispose();
}
