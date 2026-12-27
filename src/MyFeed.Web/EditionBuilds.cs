using System.Collections.Concurrent;
using MyFeed.Channels;
using MyFeed.Core;
using MyFeed.Core.Access;
using MyFeed.Core.Asking;
using MyFeed.Core.Fetching;
using MyFeed.Storage;

namespace MyFeed.Web;

public enum BuildState { None, Running, Built, NothingNew, Busy, Failed }

/// <summary>Editions that readers asked for. They are built in the background, so nobody has to keep the page open.</summary>
public sealed class EditionBuilds(
    AllDocuments all, ISecretStore secrets, IWebFetcher web, IClaudeKeys claude, TimeProvider clock, LocalTime local, IHostApplicationLifetime app, ILogger<EditionBuilds> log)
{
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(90);

    private static readonly TimeSpan IsNews = TimeSpan.FromHours(1);

    private sealed record Build(BuildState State, DateTimeOffset Since);

    private readonly ConcurrentDictionary<string, Build> _last = new();
    // One after the other, because the web app has little memory.
    private readonly SemaphoreSlim _one = new(1);

    /// <summary>How the last build went, for an hour. Also forgotten when the app restarts, which ends a build.</summary>
    public BuildState Of(string userId) =>
        _last.GetValueOrDefault(userId) is { } last && (last.State == BuildState.Running || clock.GetUtcNow() - last.Since < IsNews) ? last.State : BuildState.None;

    /// <summary>Does nothing when a build of this person is under way.</summary>
    public void Start(string userId)
    {
        var mine = new Build(BuildState.Running, clock.GetUtcNow());
        var now = _last.AddOrUpdate(userId, mine, (_, last) => last.State == BuildState.Running ? last : mine);
        if (!ReferenceEquals(now, mine)) return;
        _ = Task.Run(async () => _last[userId] = new Build(await BuildAsync(userId), clock.GetUtcNow()));
    }

    private async Task<BuildState> BuildAsync(string userId)
    {
        try
        {
            await _one.WaitAsync(app.ApplicationStopping);
            try
            {
                using var tooLong = new CancellationTokenSource(Longest, clock);
                using var end = CancellationTokenSource.CreateLinkedTokenSource(app.ApplicationStopping, tooLong.Token);
                var keys = new KeysDesk(secrets, userId, claude);
                var run = new FeedRun(User.StoreOf(all.Store, userId), web, new OwnClaude(claude, keys), clock, local, await keys.ReadAsync(Service.X, end.Token));
                return await run.BuildNowAsync(end.Token) switch
                {
                    BuildResult.Built => BuildState.Built,
                    BuildResult.NothingNew => BuildState.NothingNew,
                    _ => BuildState.Busy,
                };
            }
            finally { _one.Release(); }
        }
        catch (Exception e)
        {
            log.LogError(e, "An edition that was asked for could not be built.");
            return BuildState.Failed;
        }
    }
}
