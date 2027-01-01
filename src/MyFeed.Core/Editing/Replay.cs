using MyFeed.Core.Asking;
using MyFeed.Core.Collecting;
using MyFeed.Core.Reading;
using MyFeed.Core.Sources;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Core.Editing;

/// <summary>Rebuilds editions for a range of days into another store, from stored items only.</summary>
public sealed class Replay(IDocumentStore real, LocalTime local)
{
    public sealed record Plan(IReadOnlyList<Item> Items, IReadOnlyList<DateTimeOffset> Moments, decimal ExpectedCost);

    public async Task<Plan> PlanAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = (local.At(from, TimeOnly.MinValue), local.At(to.AddDays(1), TimeOnly.MinValue));
        var items = (await new ItemLog(real).ReadAsync(from.AddDays(-1), to.AddDays(1), ct)).Where(i => i.Collected >= start && i.Collected < end).ToList();

        // One for each day, and the one after, for what came in later on the last day.
        var time = new TimeOnly(((await real.ReadAsync<Preferences>(Documents.Preferences, ct))?.Value ?? new Preferences()).EditionHour, 0);
        var moments = Enumerable.Range(0, to.DayNumber - from.DayNumber + 2).Select(day => local.At(from.AddDays(day), time)).ToList();

        var busy = moments.Zip(moments.Prepend(start)).Count(m => items.Any(i => i.Collected > m.Second && i.Collected <= m.First));
        var editor = ClaudeSteps.Defaults[Step.Edition].Model;
        var cost = items.Count * Prices.CostOf("claude-haiku-5-5", new ClaudeUsage(1_200 + 8_000, 120 + 300))
            + busy * Prices.CostOf(editor, new ClaudeUsage(5_000, 5_000))
            + items.Count * Prices.CostOf(editor, new ClaudeUsage(200, 0));
        return new Plan(items, moments, cost);
    }

    /// <param name="claude">Records what it costs in the real store.</param>
    public async Task RunAsync(Plan plan, IDocumentStore target, ClaudeSteps claude, CancellationToken ct = default)
    {
        await CopyAsync<ChannelList>(Documents.Channels, target, ct);
        await CopyAsync<TopicList>(Documents.Topics, target, ct);
        await CopyAsync<Settings>(Documents.Settings, target, ct);
        await CopyAsync<PeopleList>(Documents.People, target, ct);
        await CopyAsync<Preferences>(Documents.Preferences, target, ct);
        await CopyAsync<Learned>(Documents.Learned, target, ct);
        foreach (var item in plan.Items) await CopyAsync<Article>(Documents.Article(item.Id), target, ct);

        var clock = new StoppedClock();
        var copied = new HashSet<string>();
        foreach (var moment in plan.Moments)
        {
            clock.Now = moment;
            foreach (var day in plan.Items.Where(i => i.Collected <= moment && copied.Add(i.Id)).GroupBy(i => DateOnly.FromDateTime(i.Collected.UtcDateTime)))
                await target.AppendAsync(Documents.Items(day.Key), [.. day], ct);

            await new Screening(target, claude, clock).RunAsync(ct);
            await new EditionStage(target, claude, clock, local).RunAsync(ct);
            await new SummaryStage(target, claude, clock).RunAsync(ct);
            // Nobody reads these, and unread stories would hold back those of the next days.
            await new ReadingDesk(target, clock, local).MarkReadAsync(moment, ct);
        }
    }

    private async Task CopyAsync<T>(string name, IDocumentStore target, CancellationToken ct)
    {
        if (await real.ReadAsync<T>(name, ct) is { } document) await target.TryCreateAsync(name, document.Value, ct);
    }

    private sealed class StoppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }
}
