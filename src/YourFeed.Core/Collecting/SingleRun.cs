using YourFeed.Storage;

namespace YourFeed.Core.Collecting;

public sealed class LeaseLostException() : Exception("The run was stopped because another one took over.");

/// <summary>Lets one run happen at a time, wherever it runs.</summary>
public sealed class SingleRun(IDocumentStore store, TimeProvider clock)
{
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RenewEvery = TimeSpan.FromSeconds(20);

    /// <summary>False when another run is in progress.</summary>
    public async Task<bool> TryAsync(Func<CancellationToken, Task> run, CancellationToken ct = default)
    {
        var lease = await store.TryAcquireLeaseAsync(Documents.RunLease, Duration, ct);
        if (lease is null) return false;

        using var lost = new CancellationTokenSource();
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var token = CancellationTokenSource.CreateLinkedTokenSource(ct, lost.Token);
        var renewing = KeepAsync(lease, lost, ended.Token);
        try
        {
            await run(token.Token);
        }
        catch (OperationCanceledException) when (lost.IsCancellationRequested)
        {
            throw new LeaseLostException();
        }
        finally
        {
            await ended.CancelAsync();
            await renewing;
            await lease.ReleaseAsync(CancellationToken.None);
        }
        return true;
    }

    private async Task KeepAsync(ILease lease, CancellationTokenSource lost, CancellationToken ended)
    {
        var renewed = clock.GetUtcNow();
        try
        {
            while (true)
            {
                await Task.Delay(RenewEvery, clock, ended);
                var held = true;
                try
                {
                    if (held = await lease.TryRenewAsync(ended)) renewed = clock.GetUtcNow();
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // A passing fault is fine for as long as the lease can't have run out.
                    held = clock.GetUtcNow() - renewed < Duration - RenewEvery;
                }
                if (held) continue;
                await lost.CancelAsync();
                return;
            }
        }
        catch (OperationCanceledException) when (ended.IsCancellationRequested) { }
    }
}
