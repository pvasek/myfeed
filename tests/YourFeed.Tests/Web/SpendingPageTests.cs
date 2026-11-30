using System.Net.Http.Json;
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

    public void Dispose() => _app.Dispose();
}
