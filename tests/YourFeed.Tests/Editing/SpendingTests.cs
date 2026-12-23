using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Storage;

namespace YourFeed.Tests.Editing;

public sealed class SpendingTests : IDisposable
{
    private readonly EditingWorld _world = new();

    public SpendingTests() => _world.Claude.On(Step.Screen, _ => (object)new { keep = false, reason = "r", topics = Array.Empty<string>(), kind = "article", needsAction = false });

    private async Task<SpendingMonth> Month() => await new Spending(_world.Store, _world.Clock).MonthAsync();

    [Theory]
    [InlineData("claude-haiku-5-5", 100_000, 10_000, 0.015)]
    [InlineData("claude-haiku-5-5", 100_001, 10_000, 0.0750005)]
    [InlineData("claude-sonnet-5-6", 1_000_000, 100_000, 3)]
    [InlineData("claude-opus-5-5", 1_000_000, 100_000, 6)]
    public void A_call_costs_what_the_price_list_says(string model, long input, long output, double dollars) =>
        Assert.Equal((decimal)dollars, Prices.CostOf(model, new ClaudeUsage(input, output)));

    [Fact]
    public void A_model_without_a_known_price_counts_as_the_most_expensive() =>
        Assert.True(Prices.CostOf("claude-new", new ClaudeUsage(1_000_000, 0)) >= Prices.CostOf("claude-opus-5-5", new ClaudeUsage(1_000_000, 0)));

    [Fact]
    public async Task Each_call_is_recorded_by_step_with_its_cost()
    {
        _world.Claude.Usage = new ClaudeUsage(1_000_000 / 10, 10_000);
        await _world.Collected("a");
        await _world.Collected("b");
        await _world.Screen();

        var step = Assert.Single((await Month()).Steps);
        Assert.Equal((Step.Screen, 2, 0.03m), (step.Step, step.Calls, step.Cost));
    }

    [Theory]
    [InlineData(ClaudeStop.Refused)]
    [InlineData(ClaudeStop.CutOff)]
    [InlineData(ClaudeStop.WrongShape)]
    public async Task Calls_without_a_usable_answer_cost_too(ClaudeStop stop)
    {
        await _world.Collected("a");
        _world.Claude.On(Step.Screen, _ => _world.Claude.Raw("", stop));
        await _world.Screen();

        Assert.Equal(2, (await Month()).Steps.Single().Calls);
    }

    [Fact]
    public async Task At_the_limit_no_call_is_made_and_items_are_kept()
    {
        await _world.Store.TryCreateAsync(Documents.Settings, new Settings { MonthlyLimit = 0.01m });
        _world.Claude.Usage = new ClaudeUsage(100_000, 10_000);
        await _world.Collected("a");
        await _world.Screen();
        await _world.Collected("b");
        await _world.Screen();

        Assert.Single(_world.Claude.Calls);
        var verdict = await _world.VerdictOf("b");
        Assert.Equal((true, "Not screened"), (verdict.Keep, verdict.Reason));
        Assert.True((await Month()).LimitReached);
    }

    [Fact]
    public async Task A_new_month_starts_from_nothing()
    {
        await _world.Store.TryCreateAsync(Documents.Settings, new Settings { MonthlyLimit = 0.01m });
        _world.Claude.Usage = new ClaudeUsage(100_000, 10_000);
        await _world.Collected("a");
        await _world.Screen();
        _world.Clock.Advance(TimeSpan.FromDays(4));

        Assert.Equal((0m, false), ((await Month()).Total, (await Month()).LimitReached));
        await _world.Collected("b");
        await _world.Screen();
        Assert.Equal(2, _world.Claude.Calls.Count);
    }

    [Fact]
    public async Task The_limit_is_twenty_dollars_unless_changed() => Assert.Equal(20m, (await Month()).Limit);

    [Fact]
    public async Task Spending_by_another_process_counts()
    {
        await _world.Store.TryCreateAsync(Documents.Settings, new Settings { MonthlyLimit = 1 });
        var steps = _world.Steps;
        await new Spending(_world.Store, _world.Clock).RecordAsync(Step.Ask, "claude-opus-5-5", new ClaudeUsage(1_000_000, 0));

        await Assert.ThrowsAsync<ClaudeLimitException>(() => steps.AskAsync<object>(Step.Screen, "", new { }, Schema.Of()));
    }

    public void Dispose() => _world.Dispose();
}
