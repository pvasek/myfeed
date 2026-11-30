using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using YourFeed.Storage;
using YourFeed.Web;

namespace YourFeed.Tests.Web;

/// <summary>The real web app over a temporary folder.</summary>
public sealed class WebApp : WebApplicationFactory<WebProgram>
{
    private readonly string _folder = Directory.CreateTempSubdirectory("yourfeed-test-").FullName;

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public YourFeed.Tests.Editing.FakeClaude Claude { get; } = new();

    public YourFeed.Tests.Collecting.FakeWeb Web { get; } = new();

    public IDocumentStore Store => new FolderDocumentStore(_folder);

    /// <summary>Signed in through the laptop bypass unless a test says otherwise.</summary>
    public Dictionary<string, string> Settings { get; } = new() { ["Auth:Bypass"] = "true" };

    public string EnvironmentName { get; init; } = "Development";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        // The owner's own settings and key have no place in tests.
        builder.ConfigureAppConfiguration(c =>
        {
            foreach (var secrets in c.Sources.OfType<JsonConfigurationSource>().Where(s => s.Path == "secrets.json").ToList()) c.Sources.Remove(secrets);
        });
        builder.UseSetting("Storage:Folder", _folder);
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock).AddSingleton<YourFeed.Core.Asking.IClaudeApi>(Claude).AddSingleton<YourFeed.Core.Fetching.IWebFetcher>(Web));
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }
}
