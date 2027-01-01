using System.Text.Json;
using MyFeed.Collector;
using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Collecting;
using MyFeed.Core.Editing;
using MyFeed.Storage;
using MyFeed.Tests.Collecting;

namespace MyFeed.Tests.Editing;

public sealed class ReplayTests : IDisposable
{
    private readonly EditingWorld _world = new();
    private readonly FakeWeb _web = new();
    private readonly StringWriter _output = new();
    private readonly string _target = Path.Combine(Path.GetTempPath(), "myfeed-replay-" + Guid.NewGuid().ToString("n"));

    private Task<int> Replay(string answer, string from = "2026-11-28", string to = "2026-11-29") =>
        new Commands(_world.Store, _web, _world.Claude, _world.Clock, new LocalTime("Europe/Berlin"), _output, new StringReader(answer))
            .RunAsync(["replay", from, to, _target]);

    private FolderDocumentStore Target => new(_target);

    private async Task Collected(string id, int day, int hour)
    {
        var at = new DateTimeOffset(2026, 11, day, hour, 0, 0, TimeSpan.Zero);
        await new ItemLog(_world.Store).AppendAsync([new Item(id, "c", "Title " + id, "https://example.com/" + id, "Excerpt", at, at)], at);
        await _world.Store.TryCreateAsync(Documents.Article(id), new Article(TextKind.Full, "Text of " + id, null));
    }

    private async Task Scenario()
    {
        await Collected("a", 28, 4); await Collected("b", 28, 10); await Collected("out", 28, 10); await Collected("c", 29, 10); await Collected("later", 30, 10);
        _world.Clock.Advance(TimeSpan.FromDays(5));
        _world.Claude.On(Step.Screen, d => new { keep = d.GetProperty("title").GetString() != "Title out", reason = "r", topics = Array.Empty<string>(), kind = "article", needsAction = false });
        _world.Claude.On(Step.Edition, d => new { stories = d.GetProperty("items").EnumerateArray().Select(i => new { story = (int?)null, items = new[] { i.GetProperty("id").GetInt32() }, title = "S " + i.GetProperty("title").GetString(), subtitle = "", topic = "", developing = false, reason = "" }) });
        _world.Claude.On(Step.Summary, _ => (object)new { summary = "Summary." });
    }

    private async Task<Dictionary<string, byte[]>> Everything()
    {
        var all = new Dictionary<string, byte[]>();
        foreach (var name in (await _world.Store.ListAsync("")).Where(n => !n.StartsWith("claude/"))) all[name] = (await _world.Store.ReadBytesAsync(name))!;
        return all;
    }

    [Fact]
    public async Task Editions_are_rebuilt_day_by_day_from_stored_items_only()
    {
        await Scenario();

        Assert.Equal(0, await Replay("yes"));

        var editions = await Target.ListAsync(Documents.EditionsFolder);
        Assert.Equal(["editions/2026-11-28T0500.json", "editions/2026-11-29T0500.json", "editions/2026-11-30T0500.json"], editions);
        var titles = new List<string>();
        foreach (var e in editions) titles.AddRange((await Target.ReadAsync<Edition>(e))!.Value.Tiles.Select(t => t.Title));
        Assert.Equal(["S Title a", "S Title b", "S Title c"], titles);
        Assert.Empty(_web.Requests);
    }

    [Fact]
    public async Task Unread_stories_of_the_days_before_hold_nothing_back()
    {
        await Scenario();
        for (var i = 0; i < 30; i++) await Collected($"m{i}", 28, 3);
        await Replay("yes");
        Assert.Equal("S Title b", (await Target.ReadAsync<Edition>("editions/2026-11-29T0500.json"))!.Value.Tiles.Single().Title);
    }

    [Fact]
    public async Task They_come_out_at_the_time_that_is_set()
    {
        await Scenario();
        await _world.Store.TryCreateAsync(Documents.Preferences, new MyFeed.Core.Tuning.Preferences { EditionHour = 18 });
        await Replay("yes");
        Assert.Equal(["editions/2026-11-28T1700.json", "editions/2026-11-29T1700.json"], await Target.ListAsync(Documents.EditionsFolder));
    }

    [Fact]
    public async Task The_real_data_is_untouched()
    {
        await Scenario();
        var before = await Everything();
        await Replay("yes");
        var after = await Everything();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(before, b => Assert.Equal(b.Value, after[b.Key]));
    }

    [Fact]
    public async Task The_expected_cost_is_printed_before_anything_is_asked()
    {
        await Scenario();
        Assert.Equal(1, await Replay("no"));
        Assert.Contains("4 items", _output.ToString());
        Assert.Contains("$", _output.ToString());
        Assert.Empty(_world.Claude.Calls);
        Assert.False(Directory.Exists(_target));
    }

    [Fact]
    public async Task Without_an_answer_nothing_is_asked()
    {
        await Scenario();
        Assert.Equal(1, await Replay(""));
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task What_it_costs_counts_towards_the_real_month()
    {
        await Scenario();
        await Replay("yes");
        Assert.NotEmpty((await new Spending(_world.Store, _world.Clock).MonthAsync()).Steps);
    }

    [Fact]
    public async Task The_result_is_printed_to_be_judged()
    {
        await Scenario();
        await Replay("yes");
        Assert.Contains("S Title a", _output.ToString());
        Assert.Contains("Summary.", _output.ToString());
        Assert.Contains("Left out", _output.ToString());
    }

    [Fact]
    public async Task A_folder_that_is_not_empty_is_refused()
    {
        await Scenario();
        Directory.CreateDirectory(_target);
        await File.WriteAllTextAsync(Path.Combine(_target, "precious.txt"), "x");
        Assert.Equal(73, await Replay("yes"));
        Assert.Empty(_world.Claude.Calls);
    }

    [Theory]
    [InlineData("yesterday", "2026-11-29")]
    [InlineData("2026-11-29", "2026-11-28")]
    [InlineData("2020-01-01", "2026-11-28")]
    public async Task Days_that_make_no_sense_are_refused(string from, string to) => Assert.Equal(64, await Replay("yes", from, to));

    public void Dispose()
    {
        _world.Dispose();
        if (Directory.Exists(_target)) Directory.Delete(_target, recursive: true);
    }
}
