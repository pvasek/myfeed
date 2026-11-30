using YourFeed.Collector;
using YourFeed.Core;

namespace YourFeed.Tests.Collecting;

public sealed class CollectorProgramTests : IDisposable
{
    private readonly CollectingWorld _world = new();
    private readonly StringWriter _output = new();

    private Task<int> Run(params string[] args) => new Commands(_world.Store, _world.Web, new YourFeed.Tests.Editing.FakeClaude(), _world.Clock, new YourFeed.Core.LocalTime("Europe/Berlin"), _output).RunAsync(args);

    [Fact]
    public async Task Run_collects_and_reports_what_came()
    {
        await _world.Follow("https://example.com/feed.xml");
        _world.Web.Serve("https://example.com/feed.xml", Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));

        Assert.Equal(0, await Run("run"));

        Assert.Single(await _world.Items());
        Assert.Contains("1 new item", _output.ToString());
    }

    [Theory]
    [InlineData]
    [InlineData("nonsense")]
    public async Task An_unknown_command_explains_itself(params string[] args)
    {
        Assert.Equal(64, await Run(args));
        Assert.Contains("run", _output.ToString());
    }

    public void Dispose() => _world.Dispose();

    [Fact]
    public async Task A_run_while_another_is_running_changes_nothing()
    {
        await _world.Follow("https://example.com/feed.xml");
        _world.Web.Serve("https://example.com/feed.xml", Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));
        await _world.Store.TryAcquireLeaseAsync("runs/lease.json", TimeSpan.FromSeconds(60));

        Assert.Equal(0, await Run("run"));

        Assert.Empty(await _world.Items());
        Assert.Empty(_world.Web.Requests);
        Assert.Contains("already running", _output.ToString());
    }

    [Fact]
    public async Task Run_also_gets_the_article_texts()
    {
        await _world.Follow("https://example.com/feed.xml");
        _world.Web.Serve("https://example.com/feed.xml", Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));

        await Run("run");

        var item = Assert.Single(await _world.Items());
        Assert.NotNull(await _world.Store.ReadAsync<Article>(Documents.Article(item.Id)));
    }

    [Fact]
    public async Task A_crash_is_reported_and_ends_the_program_with_a_failure()
    {
        Assert.Equal(70, await CollectorProgram.GuardAsync(() => throw new UnauthorizedAccessException("Access is denied."), _output));
        Assert.Contains("Access is denied.", _output.ToString());
    }

    [Fact]
    public async Task Without_a_crash_the_commands_own_result_counts() => Assert.Equal(64, await CollectorProgram.GuardAsync(() => Task.FromResult(64), _output));
}
