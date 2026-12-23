using System.Globalization;
using YourFeed.Storage;

namespace YourFeed.Core.Asking;

public static class Prices
{
    // Dollars per million tokens, input and output.
    private static readonly Dictionary<string, (decimal Input, decimal Output)> PerMillion = new()
    {
        ["claude-haiku-5-5"] = (0.10m, 0.50m),
        ["claude-sonnet-5-6"] = (2, 10),
        ["claude-opus-5-5"] = (4, 20),
        ["claude-fable-5-2"] = (8, 40),
    };

    /// <summary>Above this many input tokens Haiku costs five times as much.</summary>
    public const long HaikuStep = 100_000;

    public static decimal CostOf(string model, ClaudeUsage usage)
    {
        var (input, output) = PerMillion.TryGetValue(model, out var known) ? known : PerMillion["claude-fable-5-2"];
        if (model == "claude-haiku-5-5" && usage.Input > HaikuStep) (input, output) = (input * 5, output * 5);
        return (usage.Input * input + usage.Output * output) / 1_000_000;
    }
}

public sealed record SpendingMonth(string Month, decimal Total, decimal Limit, IReadOnlyList<SpendingStep> Steps)
{
    public bool LimitReached => Total >= Limit;
}

public sealed record SpendingStep(string Step, int Calls, decimal Cost);

/// <summary>What Claude has cost this month (UTC).</summary>
public sealed class Spending(IDocumentStore store, TimeProvider clock)
{
    public sealed record Call(string Id, DateTimeOffset At, string Step, string Model, long Input, long Output, decimal Cost) : ILogRecord;

    public Task RecordAsync(string step, string model, ClaudeUsage usage, CancellationToken ct = default) =>
        store.AppendAsync(Documents.Usage(Month), [new Call(Guid.NewGuid().ToString("n"), clock.GetUtcNow(), step, model,
            usage.Input, usage.Output, Prices.CostOf(model, usage))], ct);

    public async Task<SpendingMonth> MonthAsync(CancellationToken ct = default)
    {
        var calls = await store.ReadLogAsync<Call>(Documents.Usage(Month), ct);
        var settings = (await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings();
        return new SpendingMonth(Month, calls.Sum(c => c.Cost), settings.MonthlyLimit,
            [.. calls.GroupBy(c => c.Step).Select(s => new SpendingStep(s.Key, s.Count(), s.Sum(c => c.Cost))).OrderByDescending(s => s.Cost)]);
    }

    public async Task<IReadOnlyList<Call>> RecentAsync(TimeSpan time, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var calls = new List<Call>();
        foreach (var month in new[] { now - time, now }.Select(t => t.ToString("yyyy-MM", CultureInfo.InvariantCulture)).Distinct())
            calls.AddRange((await store.ReadLogAsync<Call>(Documents.Usage(month), ct)).Where(c => c.At > now - time));
        return calls;
    }

    private string Month => clock.GetUtcNow().ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
