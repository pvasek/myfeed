using YourFeed.Core;
using YourFeed.Storage;
using YourFeed.Collector;

namespace YourFeed.Tests.Collecting;

public sealed class ImportTests : IDisposable
{
    private readonly CollectingWorld _world = new();
    private readonly string _seed = Directory.CreateTempSubdirectory("yourfeed-seed-").FullName;
    private readonly StringWriter _output = new();

    private Task<int> Import(string opml)
    {
        File.WriteAllText(Path.Combine(_seed, "subscriptions.opml"), opml);
        return new Commands(_world.Store, _world.Web, new YourFeed.Tests.Editing.FakeClaude(), _world.Clock, new YourFeed.Core.LocalTime("Europe/Berlin"), _output).RunAsync(["import", _seed]);
    }

    private async Task<IReadOnlyList<Channel>> Channels() =>
        (await _world.Store.ReadAsync<ChannelList>(Documents.Channels))?.Value.Channels ?? [];

    private static string Opml(string body) => $"<?xml version=\"1.0\"?><opml version=\"1.0\"><body>{body}</body></opml>";

    private static string Feed(string address, string title = "Example") => $"<outline type=\"rss\" text=\"{title}\" title=\"{title}\" xmlUrl=\"{address}\"/>";

    [Fact]
    public async Task Feeds_become_channels_with_title_and_folder_labels()
    {
        Assert.Equal(0, await Import(Opml($"<outline text=\"Tech\" title=\"Tech\">{Feed("https://a.example/feed", "A")}</outline>{Feed("https://b.example/feed", "B")}")));

        var channels = await Channels();
        Assert.Equal(["A", "B"], channels.Select(c => c.Title));
        Assert.Equal(["Tech"], channels[0].Labels);
        Assert.Empty(channels[1].Labels);
    }

    [Fact]
    public async Task A_feed_in_two_folders_is_one_channel_with_both_labels()
    {
        await Import(Opml($"<outline text=\"X\">{Feed("https://a.example/feed")}</outline><outline text=\"Y\">{Feed("https://a.example/feed")}</outline>"));

        Assert.Equal(["X", "Y"], Assert.Single(await Channels()).Labels);
    }

    [Fact]
    public async Task Importing_twice_adds_nothing()
    {
        var opml = Opml(Feed("https://a.example/feed"));
        await Import(opml);
        var before = await Channels();
        await Import(opml);

        Assert.Equal(before.Select(c => c.Id), (await Channels()).Select(c => c.Id));
    }

    [Theory]
    [InlineData("http://a.example/feed")]
    [InlineData("https://A.example/feed/")]
    [InlineData("https://a.example:443/feed#top")]
    [InlineData("https://www.a.example/feed")]
    public async Task The_same_address_written_differently_is_the_same_channel(string address)
    {
        await Import(Opml(Feed("https://a.example/feed")));
        await Import(Opml(Feed(address)));

        Assert.Single(await Channels());
    }

    [Fact]
    public async Task Addresses_that_differ_in_path_or_query_are_different_channels()
    {
        await Import(Opml(Feed("https://a.example/feed?tag=1") + Feed("https://a.example/feed?tag=2") + Feed("https://a.example/Feed")));
        Assert.Equal(3, (await Channels()).Count);
    }

    [Theory]
    [InlineData("ftp://a.example/feed")]
    [InlineData("not an address")]
    [InlineData("")]
    public async Task What_is_not_a_web_address_is_skipped_and_reported(string address)
    {
        Assert.Equal(0, await Import(Opml(Feed(address) + Feed("https://a.example/feed"))));
        Assert.Single(await Channels());
        Assert.Contains("1 skipped", _output.ToString());
    }

    [Fact]
    public async Task A_missing_folder_or_file_explains_itself()
    {
        Assert.Equal(66, await new Commands(_world.Store, _world.Web, new YourFeed.Tests.Editing.FakeClaude(), _world.Clock, new YourFeed.Core.LocalTime("Europe/Berlin"), _output).RunAsync(["import", Path.Combine(_seed, "nope")]));
        Assert.Contains("subscriptions.opml", _output.ToString());
    }

    [Fact]
    public async Task A_damaged_file_changes_nothing()
    {
        Assert.Equal(65, await Import("<opml><body>"));
        Assert.Empty(await Channels());
    }

    public void Dispose()
    {
        _world.Dispose();
        Directory.Delete(_seed, recursive: true);
    }
}
