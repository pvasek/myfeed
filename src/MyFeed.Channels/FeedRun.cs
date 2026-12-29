using MyFeed.Channels.Articles;
using MyFeed.Channels.Sites;
using MyFeed.Channels.Social;
using MyFeed.Channels.Sources;
using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Collecting;
using MyFeed.Core.Editing;
using MyFeed.Core.Fetching;
using MyFeed.Core.Reading;
using MyFeed.Core.Sources;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Channels;

public enum BuildResult { Built, NothingNew, Busy }

/// <summary>Everything that happens to one person's feed ahead of time, from reading the sources to the edition.</summary>
public sealed class FeedRun(IDocumentStore store, IWebFetcher web, IClaudeApi claude, TimeProvider clock, LocalTime local, string? xToken)
{
    private readonly ClaudeSteps _steps = new(claude, store, clock);

    /// <summary>The regular run. Nothing when another run is in progress.</summary>
    public async Task<RunSummary?> TryRunAsync(CancellationToken ct = default)
    {
        RunSummary? summary = null;
        await new SingleRun(store, clock).TryAsync(async token =>
        {
            var collected = await PrepareAsync(token);
            await new EditionStage(store, _steps, clock, local).RunAsync(token);
            await new SummaryStage(store, _steps, clock).RunAsync(token);
            await new ExplainStage(store, _steps, clock).RunAsync(token);
            await new LearnStage(store, _steps, clock).RunAsync(token);
            await new CountStage(store, clock).RunAsync(token);
            var (resolver, desk) = (new Resolver(web, store, _steps, Resolver.KnownInstances), new SuggestionDesk(store, clock));
            await new ResolveStage(resolver, desk, xToken is not null).RunAsync(token);
            await new NewAddressStage(web, store, clock).RunAsync(token);
            await new RecheckStage(web, store, resolver, desk, clock, xToken is not null).RunAsync(token);
            summary = collected;
        }, ct);
        return summary;
    }

    /// <summary>An edition now, whatever the hour. What doesn't lead to it is left to the regular run.</summary>
    public async Task<BuildResult> BuildNowAsync(CancellationToken ct = default)
    {
        var isBuilt = false;
        var ran = await new SingleRun(store, clock).TryAsync(async token =>
        {
            await PrepareAsync(token);
            isBuilt = await new EditionStage(store, _steps, clock, local).BuildNowAsync(token);
            await new SummaryStage(store, _steps, clock).RunAsync(token);
            await new ExplainStage(store, _steps, clock).RunAsync(token);
        }, ct);
        return !ran ? BuildResult.Busy : isBuilt ? BuildResult.Built : BuildResult.NothingNew;
    }

    public IReadOnlyList<IChannelReader> Readers() =>
    [
        new FeedReader(web), new BlueskyReader(web), new MastodonReader(web), new SiteReader(web, _steps),
        new NitterReader(web, store, clock, time => Task.Delay(time, clock)), new XReader(web, store, clock, xToken),
    ];

    private async Task<RunSummary> PrepareAsync(CancellationToken ct)
    {
        var summary = await new CollectionRun(store, Readers(), clock, [.. await NitterReader.ChannelsAsync(store, clock, ct), .. await XReader.ChannelsAsync(store, xToken, ct)]).RunAsync(ct);
        await new Screening(store, _steps, clock).RunAsync(ct);
        await new ArticleStage(store, web, clock).RunAsync(ct);
        return summary;
    }
}
