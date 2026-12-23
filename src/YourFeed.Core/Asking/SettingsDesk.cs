using YourFeed.Storage;

namespace YourFeed.Core.Asking;

public sealed record StepChoice(string Step, string Model, IReadOnlyList<ModelCost> Costs);

/// <param name="PerMonth">Dollars, or nothing while too little has been used to tell.</param>
public sealed record ModelCost(string Model, decimal? PerMonth);

/// <summary>What Claude may cost, and which model does what.</summary>
public sealed class SettingsDesk(IDocumentStore store, TimeProvider clock)
{
    public static readonly IReadOnlyList<string> Models = ["claude-haiku-5-5", "claude-sonnet-5-6", "claude-opus-5-5"];

    private const decimal HighestLimit = 1000;
    private const double DaysInMonth = 30, LeastDays = 3;

    public async Task<Settings> GetAsync(CancellationToken ct = default) => (await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings();

    public async Task<bool> SetLimitAsync(decimal limit, CancellationToken ct = default)
    {
        if (limit is < 0 or > HighestLimit) return false;
        await ChangeAsync(s => s with { MonthlyLimit = limit }, ct);
        return true;
    }

    public async Task<bool> SetModelAsync(string step, string model, CancellationToken ct = default)
    {
        if (!ClaudeSteps.Defaults.ContainsKey(step) || !Models.Contains(model)) return false;
        await ChangeAsync(s => s with { Models = new Dictionary<string, string>(s.Models) { [step] = model } }, ct);
        return true;
    }

    /// <summary>What every step would cost in a month with every model, going by what it used in the last 30 days.</summary>
    public async Task<IReadOnlyList<StepChoice>> ChoicesAsync(CancellationToken ct = default)
    {
        var settings = await GetAsync(ct);
        var calls = await new Spending(store, clock).RecentAsync(TimeSpan.FromDays(DaysInMonth), ct);
        var days = calls.Count == 0 ? 0 : (clock.GetUtcNow() - calls.Min(c => c.At)).TotalDays;
        decimal? CostOf(string step, string model) => days < LeastDays ? null
            : calls.Where(c => c.Step == step).Sum(c => Prices.CostOf(model, new ClaudeUsage(c.Input, c.Output))) * (decimal)(DaysInMonth / days);
        return [.. ClaudeSteps.Defaults.Select(d => new StepChoice(d.Key, settings.Models.GetValueOrDefault(d.Key) ?? d.Value.Model,
            [.. Models.Select(m => new ModelCost(m, CostOf(d.Key, m)))]))];
    }

    private Task ChangeAsync(Func<Settings, Settings> change, CancellationToken ct) =>
        store.UpdateAsync<Settings>(Documents.Settings, s => change(s ?? new Settings()), ct);
}
