using YourFeed.Core.Collecting;

namespace YourFeed.Tests.Collecting;

public sealed class SingleRunTests : IDisposable
{
    private readonly CollectingWorld _world = new();

    private SingleRun Guard => new(_world.Store, _world.Clock);

    [Fact]
    public async Task A_run_that_cannot_take_the_lease_does_nothing()
    {
        var release = new TaskCompletionSource();
        var first = Guard.TryAsync(_ => release.Task);
        var ran = false;

        Assert.False(await Guard.TryAsync(_ => { ran = true; return Task.CompletedTask; }));
        Assert.False(ran);

        release.SetResult();
        Assert.True(await first);
    }

    [Fact]
    public async Task After_a_run_ends_the_next_can_start()
    {
        Assert.True(await Guard.TryAsync(_ => Task.CompletedTask));
        Assert.True(await Guard.TryAsync(_ => Task.CompletedTask));
    }

    [Fact]
    public async Task After_a_run_fails_the_next_can_start()
    {
        await Assert.ThrowsAsync<CrashException>(() => Guard.TryAsync(_ => throw new CrashException()));
        Assert.True(await Guard.TryAsync(_ => Task.CompletedTask));
    }

    [Fact]
    public async Task A_long_run_keeps_its_lease()
    {
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var first = Guard.TryAsync(_ => { started.SetResult(); return release.Task; });
        await started.Task; // before this there is no lease to keep
        for (var i = 0; i < 20; i++)
        {
            var before = await LeaseTag();
            do
            {
                _world.Clock.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(2);
            }
            while (await LeaseTag() == before);
        }

        Assert.False(await Guard.TryAsync(_ => Task.CompletedTask));
        release.SetResult();
        Assert.True(await first);
    }

    [Fact]
    public async Task A_run_that_loses_its_lease_is_stopped()
    {
        var started = new TaskCompletionSource();
        var run = Guard.TryAsync(async ct => { started.SetResult(); await Task.Delay(Timeout.Infinite, ct); });
        await started.Task;
        await _world.Store.TryReplaceAsync("runs/lease.json", new { Holder = Guid.NewGuid(), Until = DateTimeOffset.MaxValue },
            (await _world.Store.ReadAsync<object>("runs/lease.json"))!.Tag);

        _world.Clock.Advance(TimeSpan.FromSeconds(20));

        await Assert.ThrowsAsync<LeaseLostException>(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private async Task<string> LeaseTag() => (await _world.Store.ReadAsync<object>("runs/lease.json"))!.Tag;

    public void Dispose() => _world.Dispose();
}
