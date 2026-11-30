using System.Text.Json;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Editing;
using YourFeed.Core.Reading;
using YourFeed.Storage;
using YourFeed.Tests.Editing;

namespace YourFeed.Tests.Reading;

public sealed class AskTests : IDisposable
{
    private readonly EditingWorld _world = new();

    private AskDesk Desk => new(_world.Store, _world.Steps, _world.Clock, new LocalTime("Europe/Berlin"));

    private async Task Story(string id = "s", params string[] items)
    {
        var sources = (items.Length == 0 ? ["a"] : items).Select(i => new StorySource(i, "c", "Example", "Title " + i, null, "Excerpt of " + i, _world.Now, _world.Now, false));
        await _world.Store.TryCreateAsync(Documents.Story(id), new Story(id, "The story", "", "", false, [.. sources]));
    }

    private async Task<string> Ask(string question = "Why?", string story = "s")
    {
        var answer = "";
        await foreach (var part in Desk.AskAsync(story, question)) answer += part;
        return answer;
    }

    private JsonElement Data => JsonDocument.Parse(_world.Claude.CallsTo(Step.Ask)[^1].Data).RootElement;

    private void Answers(string text) => _world.Claude.On(Step.Ask, _ => _world.Claude.Raw(text));

    [Fact]
    public async Task The_answer_arrives_in_parts_and_is_complete()
    {
        await Story();
        Answers("Because of the new version.");
        var parts = new List<string>();
        await foreach (var part in Desk.AskAsync("s", "Why?")) parts.Add(part);

        Assert.True(parts.Count > 1);
        Assert.Equal("Because of the new version.", string.Concat(parts));
    }

    [Fact]
    public async Task The_question_comes_with_the_stored_texts_of_the_story()
    {
        await Story("s", "a", "b");
        await _world.Store.TryCreateAsync(Documents.Article("a"), new Article(TextKind.Full, "The whole text of a", null));
        Answers("x");
        await Ask("What changed?");

        Assert.Equal("What changed?", Data.GetProperty("question").GetString());
        Assert.Equal(["The whole text of a", "Excerpt of b"], Data.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("text").GetString()));
        Assert.Equal("claude-opus-5-5", _world.Claude.Calls.Single().Model);
    }

    [Fact]
    public async Task Claude_is_told_to_say_when_the_sources_do_not_cover_the_question()
    {
        await Story();
        Answers("x");
        await Ask();
        Assert.Contains("do not cover", _world.Claude.Calls.Single().Instructions);
    }

    [Fact]
    public async Task Asking_about_a_story_that_does_not_exist_is_refused() =>
        Assert.Equal(AskProblem.NoStory, (await Assert.ThrowsAsync<AskException>(() => Ask(story: "nothing"))).Problem);

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task A_question_must_have_one_to_a_thousand_characters(int length)
    {
        await Story();
        Assert.Equal(AskProblem.Question, (await Assert.ThrowsAsync<AskException>(() => Ask(new string('?', length)))).Problem);
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task Twenty_questions_a_day_are_answered()
    {
        await Story();
        Answers("x");
        for (var i = 0; i < 20; i++) await Ask();

        Assert.Equal(AskProblem.DailyLimit, (await Assert.ThrowsAsync<AskException>(() => Ask())).Problem);
        Assert.Equal(20, _world.Claude.Calls.Count);

        _world.Clock.Advance(TimeSpan.FromHours(24));
        Assert.Equal("x", await Ask());
    }

    [Fact]
    public async Task The_day_is_the_owners_day_also_across_months()
    {
        await Story();
        Answers("x");
        _world.Clock.Advance(new DateTimeOffset(2026, 11, 30, 22, 30, 0, TimeSpan.Zero) - _world.Now); // 23:30 in Berlin
        for (var i = 0; i < 20; i++) await Ask();
        await Assert.ThrowsAsync<AskException>(() => Ask());
        _world.Clock.Advance(TimeSpan.FromMinutes(45)); // 00:15 on 1 December in Berlin, still November in UTC
        Assert.Equal("x", await Ask());
        _world.Clock.Advance(TimeSpan.FromHours(1)); // December in UTC too
        for (var i = 0; i < 19; i++) await Ask();
        await Assert.ThrowsAsync<AskException>(() => Ask());
    }

    [Fact]
    public async Task A_question_counts_towards_spending()
    {
        await Story();
        Answers("x");
        await Ask();
        var step = Assert.Single((await new Spending(_world.Store, _world.Clock).MonthAsync()).Steps);
        Assert.Equal((Step.Ask, 1, 0.006m), (step.Step, step.Calls, step.Cost));
    }

    [Fact]
    public async Task At_the_spending_limit_the_question_is_refused()
    {
        await _world.Store.TryCreateAsync(Documents.Settings, new Settings { MonthlyLimit = 0 });
        await Story();
        Assert.Equal(AskProblem.SpendingLimit, (await Assert.ThrowsAsync<AskException>(() => Ask())).Problem);
    }

    [Fact]
    public async Task Neither_question_nor_answer_is_stored()
    {
        await Story();
        Answers("A secret answer");
        await Ask("A secret question");
        foreach (var name in (await _world.Store.ListAsync("")).Where(n => !n.StartsWith("stories/")))
            Assert.DoesNotContain("secret", System.Text.Encoding.UTF8.GetString((await _world.Store.ReadBytesAsync(name))!));
    }

    [Theory]
    [InlineData(ClaudeStop.Refused)]
    [InlineData(ClaudeStop.CutOff)]
    public async Task An_answer_that_ends_badly_says_so(ClaudeStop stop)
    {
        await Story();
        _world.Claude.On(Step.Ask, _ => _world.Claude.Raw("Half an", stop));
        Assert.Equal(AskProblem.Failed, (await Assert.ThrowsAsync<AskException>(() => Ask())).Problem);
    }

    [Fact]
    public async Task A_failure_says_so()
    {
        await Story();
        _world.Claude.On(Step.Ask, _ => throw new ClaudeFailedException("500"));
        Assert.Equal(AskProblem.Failed, (await Assert.ThrowsAsync<AskException>(() => Ask())).Problem);
    }

    [Fact]
    public async Task A_reader_who_walks_away_is_still_counted()
    {
        await Story();
        Answers("A long answer in several parts");
        await foreach (var _ in Desk.AskAsync("s", "Why?")) break;

        Assert.Equal(1, (await new Spending(_world.Store, _world.Clock).MonthAsync()).Steps.Single().Calls);
    }

    public void Dispose() => _world.Dispose();
}
