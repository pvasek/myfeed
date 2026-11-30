using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Tests.Collecting;

public sealed class HealthTests : IDisposable
{
    private const string Good = "https://good.example/feed", Bad = "https://bad.example/feed";
    private readonly CollectingWorld _world = new();

    private async Task<ChannelHealth> Health(Channel channel) =>
        (await _world.Store.ReadAsync<HealthList>(Documents.Health))!.Value.Of(channel.Id);

    private void ServeGood() => _world.Web.Serve(Good, Feeds.Rss(("1", "First", "Fri, 27 Nov 2026 10:00:00 GMT")));

    [Fact]
    public async Task A_failing_channel_does_not_affect_the_others()
    {
        await _world.Follow(Bad);
        await _world.Follow(Good);
        _world.Web.Fail(Bad, "The page was not found (404).");
        ServeGood();

        var summary = await _world.Collect();

        Assert.Single(await _world.Items());
        Assert.Equal((2, 1), (summary.Channels, summary.Failed));
    }

    [Fact]
    public async Task Even_an_unexpected_fault_in_one_channel_does_not_affect_the_others()
    {
        var bad = await _world.Follow(Bad);
        await _world.Follow(Good);
        _world.Web.Serve(Bad, _ => throw new InvalidOperationException("secret internals"));
        ServeGood();

        await _world.Collect();

        Assert.Single(await _world.Items());
        Assert.Equal("Reading the channel failed unexpectedly (InvalidOperationException).", (await Health(bad)).LastError);
    }

    [Fact]
    public async Task Success_and_failure_are_recorded_with_the_reason()
    {
        var channel = await _world.Follow(Good);
        ServeGood();
        await _world.Collect();
        var first = _world.Clock.GetUtcNow();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        _world.Web.Fail(Good, "The page was not found (404).");
        await _world.Collect();

        var health = await Health(channel);
        Assert.Equal(first, health.LastSuccess);
        Assert.Equal(first, health.LastNewItem);
        Assert.Equal(first.AddHours(2), health.LastAttempt);
        Assert.Equal((1, "The page was not found (404)."), (health.Failures, health.LastError));
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero), health.NewestEntry);
    }

    [Fact]
    public async Task A_success_clears_the_failures()
    {
        var channel = await _world.Follow(Good);
        _world.Web.Fail(Good, "no");
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        ServeGood();
        await _world.Collect();

        var health = await Health(channel);
        Assert.Equal((0, null), (health.Failures, health.LastError));
    }

    [Fact]
    public async Task After_five_failures_a_channel_is_tried_once_a_day()
    {
        await _world.Follow(Bad);
        _world.Web.Fail(Bad, "no");
        for (var i = 0; i < 5; i++) { await _world.Collect(); _world.Clock.Advance(TimeSpan.FromHours(2)); }
        Assert.Equal(5, _world.Web.Requests.Count);

        for (var i = 0; i < 12; i++) { await _world.Collect(); _world.Clock.Advance(TimeSpan.FromHours(2)); }
        Assert.Equal(6, _world.Web.Requests.Count);
    }

    [Fact]
    public async Task A_success_after_backing_off_restores_the_normal_pace()
    {
        await _world.Follow(Good);
        _world.Web.Fail(Good, "no");
        for (var i = 0; i < 5; i++) { await _world.Collect(); _world.Clock.Advance(TimeSpan.FromHours(2)); }
        _world.Clock.Advance(TimeSpan.FromDays(1));
        ServeGood();
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        await _world.Collect();

        Assert.Equal(7, _world.Web.Requests.Count);
    }

    [Fact]
    public async Task Channels_that_wait_do_not_count_as_failed_in_the_run()
    {
        await _world.Follow(Bad);
        _world.Web.Serve(Bad, _ => throw new FetchException("wait") { RetryAfter = TimeSpan.FromHours(5) });
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));

        var summary = await _world.Collect();

        Assert.Equal((0, 0), (summary.Channels, summary.Failed));
    }

    public void Dispose() => _world.Dispose();
}
