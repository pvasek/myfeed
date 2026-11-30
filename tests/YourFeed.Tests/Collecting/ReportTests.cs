using YourFeed.Collector;
using YourFeed.Core;
using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Tests.Collecting;

public sealed class ReportTests : IDisposable
{
    private readonly CollectingWorld _world = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("yourfeed-report-").FullName;
    private readonly StringWriter _output = new();

    private Task<int> Run(params string[] args) => new Commands(_world.Store, _world.Web, new YourFeed.Tests.Editing.FakeClaude(), _world.Clock, new YourFeed.Core.LocalTime("Europe/Berlin"), _output).RunAsync(args);

    [Fact]
    public async Task The_report_lists_every_channel_with_its_outcome()
    {
        await _world.Follow("https://good.example/feed", "Good");
        await _world.Follow("https://bad.example/feed", "Bad");
        _world.Web.Serve("https://good.example/feed", Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT"), ("2", "Second", "Fri, 27 Nov 2026 11:00:00 GMT")));
        _world.Web.Fail("https://bad.example/feed", "The site refused the request (403).");

        Assert.Equal(0, await Run("report", "laptop"));

        var report = (await _world.Store.ReadAsync<ChannelReport>("reports/laptop.json"))!.Value;
        Assert.Equal([("Bad", "The site refused the request (403)."), ("Good", "2 entries")], report.Channels.Select(c => (c.Title, c.Outcome)));
    }

    [Fact]
    public async Task Making_a_report_collects_nothing()
    {
        await _world.Follow("https://good.example/feed", "Good");
        _world.Web.Serve("https://good.example/feed", Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));

        await Run("report", "laptop");

        Assert.Empty(await _world.Items());
        Assert.Equal(["reports/laptop.json", "sources/channels.json"], await _world.Store.ListAsync(""));
    }

    [Fact]
    public async Task A_comparison_lists_only_channels_that_work_in_one_place()
    {
        foreach (var name in new[] { "same", "blocked", "broken", "more" }) await _world.Follow($"https://{name}.example/feed", name);
        var rss = Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT"));
        foreach (var name in new[] { "same", "blocked", "more" }) _world.Web.Serve($"https://{name}.example/feed", rss);
        await Run("report", "laptop");
        _world.Web.Fail("https://blocked.example/feed", "The site refused the request (403).");
        _world.Web.Serve("https://more.example/feed", Feeds.Rss(("1", "a", ""), ("2", "b", "")));
        await Run("report", "azure");
        _output.GetStringBuilder().Clear();

        Assert.Equal(0, await Run("compare", "laptop", "azure"));

        var text = _output.ToString();
        Assert.Contains("1 channel differs", text);
        Assert.Contains("blocked", text);
        Assert.Contains("403", text);
        Assert.DoesNotContain("same", text);
        Assert.DoesNotContain("broken", text);
        Assert.DoesNotContain("more", text);
    }

    [Fact]
    public async Task Comparing_with_a_report_that_does_not_exist_explains_itself()
    {
        Assert.Equal(66, await Run("compare", "laptop", "azure"));
        Assert.Contains("laptop", _output.ToString());
    }

    public void Dispose()
    {
        _world.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
