using System.Text.Json;
using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Editing;
using MyFeed.Core.Reading;
using MyFeed.Storage;
using MyFeed.Tests.Editing;

namespace MyFeed.Tests.Reading;

/// <summary>Full summaries that are written before anyone opens the story.</summary>
public sealed class ExplainStageTests : IDisposable
{
    private static readonly string Long = string.Concat(Enumerable.Repeat("It got faster. ", 150));

    private readonly EditingWorld _world = new();

    public ExplainStageTests() => _world.Claude.On(Step.Explain, _ => Answer);

    private static readonly object Answer = new
    {
        sections = new[] { new { title = "What happened", paragraphs = new[] { "It got faster." }, points = Array.Empty<string>(), code = "" } },
        diagram = new { title = "", inOrder = false, boxes = Array.Empty<object>(), caption = "" }, numbers = Array.Empty<object>(), forYou = "", uncertain = "", inShort = "Faster.",
    };

    private async Task Edition(params string[] stories)
    {
        foreach (var id in stories) await Story(id, id);
        await _world.Store.TryCreateAsync(Documents.Edition(_world.Now), new Edition(_world.Now, _world.Now, [.. stories.Select(s => new Tile(s, s, "", "", 1, false, false))], []));
    }

    private async Task Story(string id, params string[] items)
    {
        foreach (var item in items) await _world.Store.TryCreateAsync(Documents.Article(item), new Article(TextKind.Full, Long, null));
        var sources = items.Select(i => new StorySource(i, "c", "Outlet", "Title", null, "", _world.Now, _world.Now, false)).ToList();
        await _world.Store.UpdateAsync<Story>(Documents.Story(id), _ => new Story(id, id, "", "", false, sources));
    }

    private Task Run() => new ExplainStage(_world.Store, _world.Steps, _world.Clock).RunAsync();

    private async Task<bool> IsWritten(string id) => await _world.Store.ReadAsync<Explainer>(Documents.Explainer(id)) is not null;

    private IEnumerable<string?> Asked => _world.Claude.CallsTo(Step.Explain).Select(c => JsonDocument.Parse(c.Data).RootElement.GetProperty("title").GetString());

    private Task Spent(decimal dollars) => _world.Store.AppendAsync(Documents.Usage(_world.Now.ToString("yyyy-MM")),
        [new Spending.Call("before", _world.Now, Step.Edition, "claude-sonnet-5-6", 0, 0, dollars)]);

    [Fact]
    public async Task Every_story_of_the_edition_is_ready_before_it_is_opened_and_paid_for_once()
    {
        await Edition("a", "b");
        await Run();
        await Run();

        Assert.True(await IsWritten("a") && await IsWritten("b"));
        Assert.Equal(["a", "b"], Asked.Order());
        var story = (await _world.Store.ReadAsync<Story>(Documents.Story("a")))!.Value;
        Assert.False((await new ExplainerDesk(_world.Store, _world.Steps).FindAsync(story)).IsDue);
    }

    [Fact]
    public async Task A_story_that_gained_a_source_is_written_again()
    {
        await Edition("a");
        await Run();
        await Story("a", "a", "more");
        await Run();
        Assert.Equal(["a", "a"], Asked);
    }

    [Fact]
    public async Task Editions_older_than_a_day_are_left_to_the_page()
    {
        await Edition("old");
        _world.Clock.Advance(TimeSpan.FromHours(24));
        await Edition("new");
        await Run();
        Assert.Equal(["new"], Asked);
    }

    [Fact]
    public async Task One_that_fails_does_not_stop_the_others_and_is_tried_again()
    {
        await Edition("a", "b");
        var fails = true;
        _world.Claude.On(Step.Explain, call => fails && call.Data.Contains("\"title\":\"a\"") ? _world.Claude.Raw("", ClaudeStop.Refused) : _world.Claude.Reply(Answer));
        await Run();
        Assert.Equal((false, true), (await IsWritten("a"), await IsWritten("b")));

        fails = false;
        await Run();
        Assert.True(await IsWritten("a"));
    }

    [Theory] // The 28th of 30 days frees $28 of $30.
    [InlineData(27.9, true)]
    [InlineData(28, false)]
    public async Task Nothing_is_written_ahead_while_the_month_is_ahead_of_its_pace(double spent, bool isWritten)
    {
        await _world.Store.TryCreateAsync(Documents.Settings, new Settings { MonthlyLimit = 30 });
        await Spent((decimal)spent);
        await Edition("a");
        await Run();
        Assert.Equal(isWritten, await IsWritten("a"));
    }

    public void Dispose() => _world.Dispose();
}
