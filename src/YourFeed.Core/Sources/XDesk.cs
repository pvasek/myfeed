using System.Globalization;
using YourFeed.Storage;

namespace YourFeed.Core.Sources;

/// <param name="Spent">Dollars this month (UTC), going by X's prices.</param>
public sealed record XPage(IReadOnlyList<string> Handles, decimal MonthlyLimit, int PerDay, decimal Spent)
{
    /// <summary>Too little is left for one more read.</summary>
    public bool IsLimitReached => MonthlyLimit - Spent < XDesk.LeastPosts * XDesk.PostPrice;
}

/// <summary>Whom to read on X, and what it may cost.</summary>
public sealed class XDesk(IDocumentStore store, TimeProvider clock)
{
    // Dollars for everything X returns, as of December 2026.
    public const decimal PostPrice = 0.005m, AccountPrice = 0.01m;

    /// <summary>X returns no fewer than this, so less can't be asked for.</summary>
    public const int LeastPosts = 5;

    private const int MostPerDay = 100;
    private const decimal HighestLimit = 1000;

    /// <summary>One paid answer. The handle is empty when accounts were looked up.</summary>
    public sealed record Read(string Id, DateTimeOffset At, string Handle, int Count, decimal Cost) : ILogRecord;

    public async Task<XPage> GetAsync(CancellationToken ct = default)
    {
        var x = ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).X;
        return new XPage(x.Handles, x.MonthlyLimit, x.PerDay, (await ReadsAsync(ct)).Sum(r => r.Cost));
    }

    /// <summary>Reads the people behind the handles in a text from now on. Returns the ones who weren't on the list.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(string text, CancellationToken ct = default)
    {
        var handles = SuggestionDesk.Read(text).Handles;
        await new SuggestionDesk(store, clock).AddHandlesAsync(string.Join(' ', handles), ct);
        IReadOnlyList<string> added = [];
        await ChangeAsync(x =>
        {
            added = [.. handles.Where(h => !x.Handles.Any(k => IsSame(k, h)))];
            return x with { Handles = [.. x.Handles, .. added] };
        }, ct);
        return added;
    }

    /// <summary>No longer reads someone on X. Their items keep their name.</summary>
    public Task RemoveAsync(string handle, CancellationToken ct = default) => ChangeAsync(x => x with { Handles = [.. x.Handles.Where(h => !IsSame(h, handle))] }, ct);

    private static bool IsSame(string a, string b) => Person.IdFor(a) == Person.IdFor(b);

    public async Task<bool> SetLimitAsync(decimal limit, CancellationToken ct = default)
    {
        if (limit is < 0 or > HighestLimit) return false;
        await ChangeAsync(x => x with { MonthlyLimit = limit }, ct);
        return true;
    }

    public async Task<bool> SetPerDayAsync(int posts, CancellationToken ct = default)
    {
        if (posts is < LeastPosts or > MostPerDay) return false;
        await ChangeAsync(x => x with { PerDay = posts }, ct);
        return true;
    }

    /// <summary>What was paid for this month.</summary>
    public Task<IReadOnlyList<Read>> ReadsAsync(CancellationToken ct = default) => store.ReadLogAsync<Read>(Documents.XUsage(Month), ct);

    public Task RecordAsync(string handle, int count, decimal price, CancellationToken ct = default) => count == 0 ? Task.CompletedTask :
        store.AppendAsync(Documents.XUsage(Month), [new Read(Guid.NewGuid().ToString("n"), clock.GetUtcNow(), handle, count, count * price)], ct);

    private string Month => clock.GetUtcNow().ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private Task ChangeAsync(Func<XSettings, XSettings> change, CancellationToken ct) =>
        store.UpdateAsync<Settings>(Documents.Settings, s => (s ?? new Settings()) with { X = change((s ?? new Settings()).X) }, ct);
}
