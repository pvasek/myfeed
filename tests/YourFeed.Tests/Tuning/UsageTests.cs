using Microsoft.Extensions.Time.Testing;
using YourFeed.Core;
using YourFeed.Core.Access;
using YourFeed.Core.Asking;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;
using YourFeed.Tests.Editing;
using YourFeed.Tests.Web;

namespace YourFeed.Tests.Tuning;

/// <summary>What was used by day, and what the month will probably cost. It is noon on 21 December, so ten more days follow.</summary>
public sealed class UsageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("yourfeed-test-").FullName;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
    private readonly FolderDocumentStore _store;
    private readonly FolderSecretStore _secrets;

    public UsageTests() => (_store, _secrets) = (new FolderDocumentStore(Path.Combine(_folder, "data"), _clock), new FolderSecretStore(Path.Combine(_folder, "keys")));

    private KeysDesk Keys => new(_secrets, "u", new FakeClaudeKeys(new FakeClaude()));

    private UsageDesk Desk => new(_store, Keys, _clock);

    private async Task HasKeys()
    {
        Assert.Null(await Keys.SaveAsync(Service.Claude, "sk-ant-a-key-that-is-long-enough-1234"));
        Assert.Null(await Keys.SaveAsync(Service.X, "a-token-of-x-that-is-long-enough-1234"));
    }

    private Task Claude(int month, int day, string step, decimal cost, int hour = 8) => _store.AppendAsync(Documents.Usage($"2026-{month:00}"),
        [new Spending.Call(Guid.NewGuid().ToString("n"), new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.Zero), step, "claude-haiku-5-5", 1, 1, cost)]);

    private Task X(int day, string handle, int count, decimal cost) => _store.AppendAsync(Documents.XUsage("2026-12"),
        [new XDesk.Read(Guid.NewGuid().ToString("n"), new DateTimeOffset(2026, 12, day, 8, 0, 0, TimeSpan.Zero), handle, count, cost)]);

    [Fact]
    public async Task Every_day_has_what_was_made_and_downloaded_with_its_cost()
    {
        await Claude(12, 19, Step.Summary, 0.25m); await Claude(12, 19, Step.Summary, 0.25m, hour: 23); await Claude(12, 20, Step.Explain, 1);
        await X(20, "", 3, 0.03m); await X(20, "ann", 10, 0.05m); await X(20, "bob", 4, 0.02m);

        var page = (await Desk.PageAsync())!;

        Assert.Equal(("2026-12", 1.5m, 0.10m), (page.Month, page.Claude.Spent, page.X.Spent));
        Assert.Equal([new DateOnly(2026, 12, 19), new DateOnly(2026, 12, 20)], page.Days.Select(d => d.Date));
        Assert.Equal([new UsagePart(Service.Claude, Step.Summary, 2, 0.5m)], page.Days[0].Parts);
        Assert.Equal([new UsagePart(Service.Claude, Step.Explain, 1, 1), new UsagePart(Service.X, UsageDesk.Accounts, 3, 0.03m), new UsagePart(Service.X, UsageDesk.Posts, 14, 0.07m)],
            page.Days[1].Parts.OrderBy(p => p.What == Step.Explain ? 0 : 1).ThenBy(p => p.What));
    }

    [Fact]
    public async Task The_average_day_goes_on_until_the_end_of_the_month()
    {
        await HasKeys();
        // 17 to 20 December: 1 dollar a day on average, although one day had nothing.
        await Claude(12, 17, Step.Screen, 1); await Claude(12, 18, Step.Screen, 2); await Claude(12, 20, Step.Screen, 1);
        await Claude(12, 21, Step.Screen, 0.25m);
        await X(20, "ann", 20, 0.10m);

        var page = (await Desk.PageAsync())!;

        Assert.Equal((4.25m, 20m, 15m, (DateOnly?)null), (page.Claude.Spent, page.Claude.Limit, page.Claude.Expected, page.Claude.LimitOn)); // the rest of today and ten days
        Assert.Equal((0.10m, 1.20m), (page.X.Spent, page.X.Expected));
        Assert.Equal(4, page.DaysKnown);
    }

    [Fact]
    public async Task Today_counts_only_when_there_is_nothing_else()
    {
        await HasKeys();
        await Claude(12, 1, Step.Screen, 5); // too long ago to say anything
        await Claude(12, 21, Step.Screen, 0.5m);
        var page = (await Desk.PageAsync())!;
        Assert.Equal((5.5m, 10.5m, 0), (page.Claude.Spent, page.Claude.Expected, page.DaysKnown));
    }

    [Fact]
    public async Task Finding_people_is_paid_once_and_not_expected_again()
    {
        await HasKeys();
        await Claude(12, 20, Step.Resolve, 2); await Claude(12, 20, Step.Screen, 0.1m); await X(20, "", 100, 1);
        var page = (await Desk.PageAsync())!;
        Assert.Equal((3.2m, 1m), (page.Claude.Expected, page.X.Expected));
    }

    [Fact]
    public async Task Nothing_is_expected_beyond_the_limit_and_its_day_is_told()
    {
        await HasKeys();
        await Claude(12, 19, Step.Screen, 4); await Claude(12, 20, Step.Screen, 4);
        var claude = (await Desk.PageAsync())!.Claude; // 8, and 12, 16 and 20 at the end of 21, 22 and 23 December
        Assert.Equal((20m, new DateOnly(2026, 12, 23)), (claude.Expected, claude.LimitOn));

        await Claude(12, 21, Step.Screen, 13);
        claude = (await Desk.PageAsync())!.Claude;
        Assert.Equal((21m, 21m, (DateOnly?)null), (claude.Spent, claude.Expected, claude.LimitOn));
    }

    [Fact]
    public async Task Without_a_key_nothing_more_is_expected()
    {
        await Claude(12, 20, Step.Screen, 1); await X(20, "ann", 20, 0.10m);
        var page = (await Desk.PageAsync())!;
        Assert.Equal((1m, 0.10m), (page.Claude.Expected, page.X.Expected));
    }

    [Fact]
    public async Task Days_of_the_month_before_count_at_the_start_of_a_new_one()
    {
        await HasKeys();
        await Claude(12, 31, Step.Screen, 0.1m);
        _clock.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.Zero));
        var page = (await Desk.PageAsync())!;
        Assert.Equal(("2027-01", "2026-12", 0m, 3.1m), (page.Month, page.Earlier, page.Claude.Spent, page.Claude.Expected));
    }

    [Fact]
    public async Task A_past_month_has_only_what_was_used()
    {
        await Claude(11, 30, Step.Screen, 1); await Claude(12, 1, Step.Screen, 2);
        Assert.Equal("2026-11", (await Desk.PageAsync())!.Earlier);
        var page = (await Desk.PageAsync("2026-11"))!;
        Assert.Equal((new ServiceUsage(1, null, null, null), (string?)null), (page.Claude, page.Earlier));
        Assert.NotNull((await Desk.PageAsync("2026-12"))!.Claude.Expected);
    }

    [Theory]
    [InlineData("2027-01")]
    [InlineData("2026-13")]
    [InlineData("../state")]
    public async Task There_is_no_page_for_a_month_to_come_or_nonsense(string month) => Assert.Null(await Desk.PageAsync(month));

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
