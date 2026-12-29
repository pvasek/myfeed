using MyFeed.Core;
using MyFeed.Core.Access;
using MyFeed.Core.Reading;

namespace MyFeed.Web;

/// <summary>
/// Puts a front page together once before the app takes requests, so that the first reader doesn't wait for the sign-in to the storage
/// and for code that runs for the first time. After a deployment, the old version answers until this is done.
/// </summary>
public sealed class WarmUp(IServiceProvider services, ILogger<WarmUp> log) : IHostedService
{
    private static readonly TimeSpan AtMost = TimeSpan.FromSeconds(20);

    public async Task StartAsync(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(AtMost);
        try
        {
            if (services.GetRequiredService<AccessDesk>().Administrator is not { } administrator) return;
            var store = User.StoreOf(services.GetRequiredService<AllDocuments>().Store, User.IdOf(administrator));
            await new ReadingDesk(store, services.GetRequiredService<TimeProvider>(), services.GetRequiredService<LocalTime>()).FrontAsync(limit.Token);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            // Only a head start. Pages explain their own failures.
            log.LogWarning(e, "The front page could not be prepared before the start.");
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
