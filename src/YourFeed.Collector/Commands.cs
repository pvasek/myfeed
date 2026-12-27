using System.Globalization;
using System.Xml;
using YourFeed.Channels;
using YourFeed.Channels.Articles;
using YourFeed.Channels.Sites;
using YourFeed.Channels.Social;
using YourFeed.Channels.Sources;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Core.Fetching;
using YourFeed.Core.Importing;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;

namespace YourFeed.Collector;

/// <summary>What the collector program can do for one person.</summary>
public sealed class Commands(IDocumentStore store, IWebFetcher web, IClaudeApi claude, TimeProvider clock, LocalTime local, TextWriter output, TextReader? input = null, string? xToken = null)
{
    public async Task<int> RunAsync(string[] args, CancellationToken ct = default)
    {
        switch (args)
        {
            case ["run"]:
                var ran = await new SingleRun(store, clock).TryAsync(async token =>
                {
                    var summary = await new CollectionRun(store, Readers(), clock, [.. await NitterReader.ChannelsAsync(store, clock, token), .. await XReader.ChannelsAsync(store, xToken, token)]).RunAsync(token);
                    var steps = new ClaudeSteps(claude, store, clock);
                    await new Screening(store, steps, clock).RunAsync(token);
                    await new ArticleStage(store, web, clock).RunAsync(token);
                    await new EditionStage(store, steps, clock, local).RunAsync(token);
                    await new SummaryStage(store, steps, clock).RunAsync(token);
                    await new LearnStage(store, steps, clock).RunAsync(token);
                    await new CountStage(store, clock).RunAsync(token);
                    var (resolver, desk) = (new Resolver(web, store, steps, Resolver.KnownInstances), new SuggestionDesk(store, clock));
                    await new ResolveStage(resolver, desk, xToken is not null).RunAsync(token);
                    await new NewAddressStage(web, store, clock).RunAsync(token);
                    await new RecheckStage(web, store, resolver, desk, clock, xToken is not null).RunAsync(token);
                    await output.WriteLineAsync($"{summary.NewItems} new item{(summary.NewItems == 1 ? "" : "s")}.");
                }, ct);
                if (!ran) await output.WriteLineAsync("Another run is already running.");
                return 0;

            case ["import", var folder]:
                return await ImportAsync(folder, ct);

            case ["report", var place]:
                var made = await ChannelReport.MakeAsync(store, Readers(), clock, ct);
                await store.UpdateAsync<ChannelReport>(ChannelReport.Name(place), _ => made, ct);
                await output.WriteLineAsync($"{made.Channels.Count(c => c.Works)} of {made.Channels.Count} channels answer.");
                return 0;

            case ["compare", var here, var there]:
                return await CompareAsync(here, there, ct);

            case ["replay", var from, var to, var target]:
                return await ReplayAsync(from, to, target, ct);

            case ["check-resolver", var folder]:
                return await CheckResolverAsync(folder, ct);

            default:
                await output.WriteLineAsync("Commands, for the administrator unless they start with --user <address>:\n  run              Collect from every channel once, for everyone.\n  import <folder>  Add the starting data in a folder.\n  report <place>   Record how every channel answers from here.\n  compare <a> <b>  List channels that work in only one of two reports.\n  check-resolver <folder>  Compare what the resolver finds with the checked table, without saving.\n  replay <from> <to> <folder>  Rebuild the editions of some days into an empty folder.");
                return 64;
        }
    }

    private async Task<int> ImportAsync(string folder, CancellationToken ct)
    {
        string? Read(string name) => File.Exists(Path.Combine(folder, name)) ? File.ReadAllText(Path.Combine(folder, name)) : null;
        var (subscriptions, handles, rejected) = (Read("subscriptions.opml"), Read("x-handles.csv"), Read("rejected-matches.csv"));
        if (subscriptions is null && handles is null)
        {
            await output.WriteLineAsync($"There is no subscriptions.opml or x-handles.csv in '{folder}'.");
            return 66;
        }
        try
        {
            if (subscriptions is not null)
            {
                var (added, skipped) = await new SubscriptionImport(store).ImportAsync(subscriptions, ct);
                await output.WriteLineAsync($"Subscriptions: {added} added, {skipped} skipped.");
            }
            if (handles is not null)
            {
                var (people, channels) = await new PeopleImport(store).ImportAsync(handles, ct);
                await output.WriteLineAsync($"People: {people} added, with {channels} new channels.");
            }
            if (Read("topics.json") is { } topics) await output.WriteLineAsync($"Topics: {await new PreferencesDesk(store).ImportTopicsAsync(topics, ct)} added.");
            if (rejected is not null) await output.WriteLineAsync($"Rejected matches: {await new PeopleImport(store).ImportRejectedAsync(rejected, ct)}.");
            return 0;
        }
        catch (Exception e) when (e is XmlException or FormatException)
        {
            await output.WriteLineAsync($"The starting data cannot be read: {e.Message}");
            return 65;
        }
    }

    private IReadOnlyList<IChannelReader> Readers() =>
    [
        new FeedReader(web), new BlueskyReader(web), new MastodonReader(web), new SiteReader(web, new ClaudeSteps(claude, store, clock)),
        new NitterReader(web, store, clock, time => Task.Delay(time, clock)), new XReader(web, store, clock, xToken),
    ];

    private async Task<int> CompareAsync(string here, string there, CancellationToken ct)
    {
        var reports = new List<ChannelReport>();
        foreach (var place in new[] { here, there })
        {
            if (await store.ReadAsync<ChannelReport>(ChannelReport.Name(place), ct) is not { } report)
            {
                await output.WriteLineAsync($"There is no report '{place}'. Make one with: report {place}");
                return 66;
            }
            reports.Add(report.Value);
        }
        var differences = reports[0].Differences(reports[1]);
        await output.WriteLineAsync(differences.Count == 1 ? "1 channel differs." : $"{differences.Count} channels differ.");
        foreach (var (a, b) in differences) await output.WriteLineAsync($"  {a.Title}: {here}: {a.Outcome} {there}: {b.Outcome}");
        return 0;
    }

    private async Task<int> ReplayAsync(string first, string last, string folder, CancellationToken ct)
    {
        if (!DateOnly.TryParse(first, CultureInfo.InvariantCulture, out var from) || !DateOnly.TryParse(last, CultureInfo.InvariantCulture, out var to)
            || from > to || to.DayNumber - from.DayNumber > 31)
        {
            await output.WriteLineAsync("Give two days, such as 2026-11-28 2026-11-29, at most a month apart.");
            return 64;
        }
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            await output.WriteLineAsync($"'{folder}' is not empty.");
            return 73;
        }

        var replay = new Replay(store, local);
        var plan = await replay.PlanAsync(from, to, ct);
        await output.WriteAsync($"{plan.Items.Count} items. Expected cost: ${plan.ExpectedCost:0.00}. Go on? (yes/no) ");
        if ((input?.ReadLine() ?? "").Trim() != "yes") return 1;

        var target = new FolderDocumentStore(folder);
        await replay.RunAsync(plan, target, new ClaudeSteps(claude, store, clock), ct);
        foreach (var name in await target.ListAsync(Documents.EditionsFolder, ct))
        {
            var edition = (await target.ReadAsync<Edition>(name, ct))!.Value;
            await output.WriteLineAsync($"\n=== {name}");
            foreach (var tile in edition.Tiles)
            {
                var story = (await target.ReadAsync<Story>(Documents.Story(tile.StoryId), ct))!.Value;
                await output.WriteLineAsync($"\n{tile.Title} ({tile.Posts})\n  {tile.Subtitle}\n  why: {tile.Reason}\n  {story.Summary?.Text}");
            }
            foreach (var item in edition.LeftOut) await output.WriteLineAsync($"Left out: {item.Title} ({item.Reason})");
        }
        return 0;
    }

    private async Task<int> CheckResolverAsync(string folder, CancellationToken ct)
    {
        var table = await File.ReadAllTextAsync(Path.Combine(folder, "x-handles.csv"), ct);
        var confirmed = PeopleImport.ChannelsIn(table);
        var rejected = new Rejections(PeopleImport.RejectedIn(await File.ReadAllTextAsync(Path.Combine(folder, "rejected-matches.csv"), ct)));

        // An empty store of its own, so that nothing known keeps a suggestion from being made, and nothing is saved.
        var empty = new FolderDocumentStore(Path.Combine(Path.GetTempPath(), "yourfeed-check-" + Guid.NewGuid().ToString("n")));
        var resolver = new Resolver(web, empty, new ClaudeSteps(claude, store, clock), Resolver.KnownInstances);
        var found = new System.Collections.Concurrent.ConcurrentBag<Suggestion>();
        await Parallel.ForEachAsync(PeopleImport.HandlesIn(table), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (handle, token) =>
        {
            foreach (var s in await resolver.ResolveAsync(handle, ct: token)) found.Add(s);
        });

        var ids = found.Select(s => (s.Handle.ToLowerInvariant(), Channel.IdFor(s.Kind, s.Address))).ToHashSet();
        var missed = confirmed.Where(c => !ids.Contains((c.Handle.ToLowerInvariant(), c.Channel.Id))).ToList();
        var wrong = found.Where(s => rejected.Has(s.Handle, s.Kind, s.Address)).ToList();
        var known = confirmed.Select(c => (c.Handle.ToLowerInvariant(), c.Channel.Id)).ToHashSet();
        var more = found.Where(s => !known.Contains((s.Handle.ToLowerInvariant(), Channel.IdFor(s.Kind, s.Address))) && !wrong.Contains(s)).ToList();

        await output.WriteLineAsync($"Confirmed channels found again: {confirmed.Count - missed.Count} of {confirmed.Count}.");
        foreach (var kind in confirmed.GroupBy(c => (c.Channel.Kind, c.Channel.IsMirror)))
            await output.WriteLineAsync($"  {kind.Key.Kind}{(kind.Key.IsMirror ? " mirrors" : "")}: {kind.Count(c => !missed.Contains(c))} of {kind.Count()}");
        await output.WriteLineAsync($"Rejected matches suggested: {wrong.Count} ({wrong.Count(s => s.IsStrong)} with strong evidence).");
        await output.WriteLineAsync($"Others suggested: {more.Count} ({more.Count(s => s.IsStrong)} with strong evidence).");
        foreach (var s in wrong) await output.WriteLineAsync($"Rejected, but suggested for {s.Handle}: {s.Address} ({(s.IsStrong ? "strong" : "weak")}: {s.Evidence})");
        foreach (var m in missed) await output.WriteLineAsync($"Not found for {m.Handle}: {m.Channel.Address}");
        foreach (var s in more.Where(s => s.IsStrong)) await output.WriteLineAsync($"{s.Handle} also: {s.Address} ({s.Evidence})");
        return 0;
    }
}
