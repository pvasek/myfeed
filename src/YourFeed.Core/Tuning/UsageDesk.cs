using System.Globalization;
using YourFeed.Core.Access;
using YourFeed.Core.Asking;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Core.Tuning;

/// <summary>Something that was paid for on one day.</summary>
/// <param name="What">A step of Claude, or posts or accounts of X.</param>
public sealed record UsagePart(Service Service, string What, int Count, decimal Cost);

public sealed record UsageDay(DateOnly Date, IReadOnlyList<UsagePart> Parts);

/// <param name="Expected">Dollars by the end of the month, never above the limit, because nothing is bought after it. Null for a month that is over, like the limit.</param>
/// <param name="LimitOn">The day on which the limit would be reached.</param>
public sealed record ServiceUsage(decimal Spent, decimal? Limit, decimal? Expected, DateOnly? LimitOn);

/// <param name="Earlier">The month before, when something was used in it.</param>
/// <param name="DaysKnown">On how many full days the expectation rests.</param>
public sealed record UsagePage(string Month, string? Earlier, int DaysKnown, ServiceUsage Claude, ServiceUsage X, IReadOnlyList<UsageDay> Days);

/// <summary>What was used and what it cost, by day, and what the month will probably cost. Months and days are UTC, as for the limits.</summary>
public sealed class UsageDesk(IDocumentStore store, KeysDesk keys, TimeProvider clock)
{
    public const string Posts = "posts", Accounts = "accounts";

    private const int LooksBack = 14;
    private const string MonthFormat = "yyyy-MM";

    /// <summary>Null when there is no such month, or it is still to come.</summary>
    public async Task<UsagePage?> PageAsync(string? month = null, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var first = new DateOnly(today.Year, today.Month, 1);
        var isCurrent = month is null;
        if (month is not null)
        {
            if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asked) || asked > first) return null;
            (isCurrent, first) = (asked == first, asked);
        }

        var days = await DaysAsync(first, ct);
        var before = await DaysAsync(first.AddMonths(-1), ct);
        decimal SpentOn(Service service) => days.SelectMany(d => d.Parts).Where(p => p.Service == service).Sum(p => p.Cost);
        var (claude, x, known) = (new ServiceUsage(SpentOn(Service.Claude), null, null, null), new ServiceUsage(SpentOn(Service.X), null, null, null), 0);
        if (isCurrent)
        {
            var recent = before.Concat(days).ToList();
            var limit = ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).MonthlyLimit;
            (claude, var claudeDays) = Expect(claude.Spent, limit, recent, Service.Claude, today, await keys.ReadAsync(Service.Claude, ct) is not null);
            (x, var xDays) = Expect(x.Spent, (await new XDesk(store, clock).GetAsync(ct)).MonthlyLimit, recent, Service.X, today, await keys.ReadAsync(Service.X, ct) is not null);
            known = Math.Max(claudeDays, xDays);
        }
        return new UsagePage(NameOf(first), before.Count > 0 ? NameOf(first.AddMonths(-1)) : null, known, claude, x, days);
    }

    /// <summary>
    /// The average day since the first use in the last two weeks goes on until the end of the month. Today isn't over, so it
    /// counts only when there is nothing else. Finding people is left out, because it is paid once for each of them.
    /// </summary>
    private static (ServiceUsage Usage, int Days) Expect(decimal spent, decimal limit, IReadOnlyList<UsageDay> days, Service service, DateOnly today, bool hasKey)
    {
        var usual = days.ToDictionary(d => d.Date, d => d.Parts.Where(p => p.Service == service && p.What is not (Step.Resolve or Accounts)).Sum(p => p.Cost));
        var past = usual.Where(d => d.Key < today && d.Key >= today.AddDays(-LooksBack) && d.Value > 0).ToList();
        var known = past.Count == 0 ? 0 : today.DayNumber - past.Min(d => d.Key).DayNumber;
        var perDay = !hasKey ? 0 : known == 0 ? usual.GetValueOrDefault(today) : past.Sum(d => d.Value) / known;

        if (spent >= limit) return (new ServiceUsage(spent, limit, spent, null), known);
        var expected = spent + Math.Max(0, perDay - usual.GetValueOrDefault(today));
        for (var day = today; ; expected += perDay)
        {
            if (expected >= limit) return (new ServiceUsage(spent, limit, limit, day), known);
            day = day.AddDays(1);
            if (day.Month != today.Month) return (new ServiceUsage(spent, limit, expected, null), known);
        }
    }

    private async Task<IReadOnlyList<UsageDay>> DaysAsync(DateOnly month, CancellationToken ct)
    {
        var claude = (await store.ReadLogAsync<Spending.Call>(Documents.Usage(NameOf(month)), ct)).Select(c => (c.At, Part: new UsagePart(Service.Claude, c.Step, 1, c.Cost)));
        var x = (await store.ReadLogAsync<XDesk.Read>(Documents.XUsage(NameOf(month)), ct)).Select(r => (r.At, Part: new UsagePart(Service.X, r.Handle == "" ? Accounts : Posts, r.Count, r.Cost)));
        return [.. claude.Concat(x).GroupBy(u => DateOnly.FromDateTime(u.At.UtcDateTime)).OrderBy(d => d.Key).Select(d => new UsageDay(d.Key,
            [.. d.GroupBy(u => (u.Part.Service, u.Part.What)).Select(p => new UsagePart(p.Key.Service, p.Key.What, p.Sum(u => u.Part.Count), p.Sum(u => u.Part.Cost)))]))];
    }

    private static string NameOf(DateOnly month) => month.ToString(MonthFormat, CultureInfo.InvariantCulture);
}
