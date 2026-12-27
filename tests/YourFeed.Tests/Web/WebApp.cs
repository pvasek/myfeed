using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using YourFeed.Core.Access;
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

    public FakeClaudeKeys ClaudeKeys { get; }

    public WebApp() => ClaudeKeys = new FakeClaudeKeys(Claude);

    /// <summary>What belongs to the administrator, who is the reader on the laptop.</summary>
    public IDocumentStore Store => StoreOf(Settings["Auth:AdminEmail"]);

    public IDocumentStore StoreOf(string email) => User.StoreOf(new FolderDocumentStore(_folder), User.IdOf(email));

    /// <summary>Signed in through the laptop bypass unless a test says otherwise.</summary>
    public Dictionary<string, string> Settings { get; } = new() { ["Auth:Bypass"] = "true", ["Auth:AdminEmail"] = "owner@example.com" };

    public string EnvironmentName { get; init; } = "Development";

    public Action<IServiceCollection> MoreServices { get; init; } = _ => { };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        // The owner's own settings and key have no place in tests.
        builder.ConfigureAppConfiguration(c =>
        {
            foreach (var secrets in c.Sources.OfType<JsonConfigurationSource>().Where(s => s.Path == "secrets.json").ToList()) c.Sources.Remove(secrets);
        });
        builder.UseSetting("Storage:Folder", _folder);
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock).AddSingleton<YourFeed.Core.Asking.IClaudeKeys>(ClaudeKeys).AddSingleton<YourFeed.Core.Fetching.IWebFetcher>(Web));
        builder.ConfigureTestServices(MoreServices);
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        foreach (var folder in new[] { _folder, _folder + "-keys" }.Where(Directory.Exists)) Directory.Delete(folder, recursive: true);
    }
}
