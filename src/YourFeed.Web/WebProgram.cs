using Azure.Identity;
using YourFeed.Channels.Fetching;
using YourFeed.Channels.Sites;
using YourFeed.Channels.Sources;
using YourFeed.Claude;
using YourFeed.Core;
using YourFeed.Core.Access;
using YourFeed.Core.Asking;
using YourFeed.Core.Fetching;
using YourFeed.Core.Reading;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;

namespace YourFeed.Web;

public sealed class WebProgram
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        if (builder.Configuration["KeyVault"] is { Length: > 0 } vault) builder.Configuration.AddAzureKeyVault(new Uri(vault), new DefaultAzureCredential());
        builder.Services.AddSingleton(services => DocumentStores.Open(services.GetRequiredService<IConfiguration>()));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(services => new LocalTime(services.GetRequiredService<IConfiguration>()["TimeZone"]));
        builder.Services.AddSingleton(services => new AccessDesk(
            services.GetRequiredService<IDocumentStore>(), services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IConfiguration>()["Auth:AdminEmail"]));
        builder.Services.AddSingleton<ItemList>();
        builder.Services.AddSingleton<StatusPage>();
        builder.Services.AddSingleton<Spending>();
        builder.Services.AddSingleton<ReadingDesk>();
        builder.Services.AddSingleton<AskDesk>();
        builder.Services.AddSingleton<ExplainerDesk>();
        builder.Services.AddSingleton<ClaudeSteps>();
        builder.Services.AddSingleton<IWebFetcher, SafeFetcher>();
        builder.Services.AddSingleton<SourcesDesk>();
        builder.Services.AddSingleton<PreferencesDesk>();
        builder.Services.AddSingleton<LearnedDesk>();
        builder.Services.AddSingleton<ArchiveDesk>();
        builder.Services.AddSingleton<SettingsDesk>();
        builder.Services.AddSingleton<SuggestionDesk>();
        builder.Services.AddSingleton<XDesk>();
        builder.Services.AddSingleton<FeedFinder>();
        builder.Services.AddSingleton<AccountFinder>();
        builder.Services.AddSingleton<SiteReader>();
        builder.Services.AddSingleton<IReadOnlyList<string>>(Resolver.KnownInstances);
        builder.Services.AddSingleton<Resolver>();
        builder.Services.AddSingleton(services => ClaudeApi.Open(services.GetRequiredService<IConfiguration>()));

        var app = builder.Build();
        app.UseProtection();
        SignIn.Use(app);
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            // Built files carry a hash of their content in their name.
            OnPrepareResponse = file =>
            {
                if (file.Context.Request.Path.StartsWithSegments("/assets")) file.Context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            },
        });

        app.MapGet("/api/status", (StatusPage status, CancellationToken ct) => status.GetAsync(ct));
        app.MapGet("/api/items", (ItemList items, CancellationToken ct) => items.GetAsync(ct));

        app.MapGet("/api/spending", (Spending spending, CancellationToken ct) => spending.MonthAsync(ct));

        app.MapGet("/images/{hash:regex(^[0-9a-f]{{32}}$)}.jpg", async (string hash, IDocumentStore store, HttpContext context, CancellationToken ct) =>
        {
            if (await store.ReadBytesAsync(Documents.Image(hash), ct) is not { } image) return Results.NotFound();
            context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.Bytes(image, "image/jpeg");
        });
        app.MapGet("/images/{**rest}", () => Results.NotFound());

        app.MapAccess();
        app.MapReading();
        app.MapSources();
        app.MapTuning();
        app.MapGet("/api/{**rest}", () => Results.NotFound());

        app.MapFallbackToFile("index.html");
        app.Run();
    }
}
