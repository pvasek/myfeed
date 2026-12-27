using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using YourFeed.Core;
using YourFeed.Core.Asking;

namespace YourFeed.Tests.Web;

public sealed class SpendingPageTests : IDisposable
{
    private readonly WebApp _app = new();

    [Fact]
    public async Task This_months_spending_is_shown_by_step()
    {
        var spending = new Spending(_app.Store, _app.Clock);
        await spending.RecordAsync(Step.Edition, "claude-opus-5-5", new ClaudeUsage(500_000, 0));
        await spending.RecordAsync(Step.Screen, "claude-haiku-5-5", new ClaudeUsage(100_000, 0));

        var month = await _app.CreateClient().GetFromJsonAsync<SpendingMonth>("/api/spending");

        Assert.Equal((2.01m, 20m, false), (month!.Total, month.Limit, month.LimitReached));
        Assert.Equal([Step.Edition, Step.Screen], month.Steps.Select(s => s.Step));
    }

    [Fact]
    public async Task Usage_by_day_is_told_over_http()
    {
        await new Spending(_app.Store, _app.Clock).RecordAsync(Step.Explain, "claude-haiku-5-5", new ClaudeUsage(100_000, 0));
        var usage = await _app.CreateClient().GetFromJsonAsync<JsonElement>("/api/usage");
        var (day, claude) = (usage.GetProperty("days")[0], usage.GetProperty("claude"));
        var part = day.GetProperty("parts")[0];
        Assert.Equal(("2026-01", "2026-01-01", 0.01m), (usage.GetProperty("month").GetString(), day.GetProperty("date").GetString(), claude.GetProperty("spent").GetDecimal()));
        Assert.Equal(("claude", Step.Explain, 1), (part.GetProperty("service").GetString(), part.GetProperty("what").GetString(), part.GetProperty("count").GetInt32()));
        Assert.Equal(HttpStatusCode.NotFound, (await _app.CreateClient().GetAsync("/api/usage/2026-02")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _app.CreateClient().GetAsync("/api/usage/2025-12")).StatusCode);
    }

    public void Dispose() => _app.Dispose();
}
