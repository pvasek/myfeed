using System.Net.Http.Json;
using YourFeed.Core;
using YourFeed.Storage;

namespace YourFeed.Tests.Web;

public sealed class StatusTests : IDisposable
{
    private readonly WebApp _app = new();

    [Fact]
    public async Task The_status_shows_the_stored_summary_of_the_last_run()
    {
        var finished = new DateTimeOffset(2026, 11, 29, 6, 0, 0, TimeSpan.Zero);
        await _app.Store.TryCreateAsync(Documents.LastRun, new RunSummary(finished, 12, 3, 1));

        var status = await _app.CreateClient().GetFromJsonAsync<Status>("/api/status");

        Assert.Equal(new RunSummary(finished, 12, 3, 1), status!.LastRun);
    }

    [Fact]
    public async Task Before_the_first_run_there_is_no_summary() =>
        Assert.Null((await _app.CreateClient().GetFromJsonAsync<Status>("/api/status"))!.LastRun);

    private sealed record Status(RunSummary? LastRun, List<Failing> Failing);

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Failing_channels_are_listed_with_their_reason_longest_failing_first()
    {
        await _app.Store.TryCreateAsync(Documents.Channels, new ChannelList([
            new Channel("a", ChannelKind.Feed, "https://a.example/feed", "A"),
            new Channel("b", ChannelKind.Feed, "https://b.example/feed", "B"),
            new Channel("c", ChannelKind.Feed, "https://c.example/feed", "C")]));
        await _app.Store.TryCreateAsync(Documents.Health, new HealthList(new Dictionary<string, ChannelHealth>
        {
            ["a"] = new() { Failures = 1, LastError = "Not found." },
            ["b"] = new() { Failures = 0 },
            ["c"] = new() { Failures = 9, LastError = "Gone.", LastSuccess = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) },
            ["removed"] = new() { Failures = 20, LastError = "x" },
        }));

        var status = await _app.CreateClient().GetFromJsonAsync<Status>("/api/status");

        Assert.Equal([("C", "Gone.", 9), ("A", "Not found.", 1)], status!.Failing.Select(f => (f.Title, f.Reason, f.Failures)));
    }

    private sealed record Failing(string Title, string Reason, int Failures, DateTimeOffset? LastSuccess);

    [Fact]
    public void Tests_never_see_the_owners_secrets()
    {
        var configuration = (Microsoft.Extensions.Configuration.IConfigurationRoot)_app.Services.GetService(typeof(Microsoft.Extensions.Configuration.IConfiguration))!;
        Assert.DoesNotContain(configuration.Providers, p => p is Microsoft.Extensions.Configuration.Json.JsonConfigurationProvider { Source.Path: "secrets.json" });
        Assert.Equal("owner@example.com", configuration["Auth:AdminEmail"]);
    }
}
