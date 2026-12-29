using MyFeed.Core.Asking;
using MyFeed.Core.Editing;
using MyFeed.Storage;

namespace MyFeed.Core.Reading;

/// <summary>Writes the full summaries of the day's stories ahead of time, so that nobody has to wait for them on the page.</summary>
public sealed class ExplainStage(IDocumentStore store, ClaudeSteps claude, TimeProvider clock)
{
    /// <summary>What still fails after a day is written when the story is opened.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromDays(1);
    private const int Parallel = 4;

    private readonly ExplainerDesk _desk = new(store, claude);
    private readonly Spending _spending = new(store, clock);

    public async Task RunAsync(CancellationToken ct = default) =>
        await System.Threading.Tasks.Parallel.ForEachAsync(await StoriesAsync(ct), new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = ct }, async (id, token) =>
        {
            if (!await IsInPaceAsync(token)) return;
            try { await _desk.WriteAsync(id, token); }
            catch (ClaudeFailedException)
            {
                // The next run tries again, and so does the page.
            }
        });

    /// <summary>The newest edition first, in the order of its page, because the budget may not last for all.</summary>
    private async Task<IReadOnlyList<string>> StoriesAsync(CancellationToken ct)
    {
        var stories = new List<string>();
        foreach (var name in (await store.ListAsync(Documents.EditionsFolder, ct)).OrderByDescending(Documents.EditionSlot))
        {
            if (Documents.EditionSlot(name) <= clock.GetUtcNow() - Recent) break;
            stories.AddRange((await store.ReadAsync<Edition>(name, ct))!.Value.Tiles.Select(t => t.StoryId));
        }
        return [.. stories.Distinct()];
    }

    /// <summary>
    /// Every day of the month frees an equal part of the limit. Otherwise these could use it up early, and then
    /// there would be no screening, editions or answers for the rest of the month.
    /// </summary>
    private async Task<bool> IsInPaceAsync(CancellationToken ct)
    {
        var (month, today) = (await _spending.MonthAsync(ct), clock.GetUtcNow());
        return month.Total < month.Limit * today.Day / DateTime.DaysInMonth(today.Year, today.Month);
    }
}
