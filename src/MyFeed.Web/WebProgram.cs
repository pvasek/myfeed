using MyFeed.Channels.Fetching;
using MyFeed.Channels.Sources;
using MyFeed.Claude;
using MyFeed.Core;
using MyFeed.Core.Access;
using MyFeed.Core.Asking;
using MyFeed.Core.Fetching;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Web;

public sealed class WebProgram
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddSingleton(services => new AllDocuments(DocumentStores.Open(services.GetRequiredService<IConfiguration>())));
        builder.Services.AddSingleton(services => SecretStores.Open(services.GetRequiredService<IConfiguration>()));
        builder.Services.AddSingleton(services => new AccessDesk(services.GetRequiredService<AllDocuments>().Store, services.GetRequiredService<ISecretStore>(),
            services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IConfiguration>()["Auth:AdminEmail"]));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(services => new LocalTime(services.GetRequiredService<IConfiguration>()["TimeZone"]));
        builder.Services.AddSingleton<IWebFetcher, SafeFetcher>();
        builder.Services.AddSingleton<IClaudeKeys>(new ClaudeKeys());
        builder.Services.AddSingleton<IReadOnlyList<string>>(Resolver.KnownInstances);
        builder.Services.AddSingleton<EditionBuilds>();
        builder.Services.AddOwnFeed();
        builder.Services.AddHostedService<WarmUp>();
        if (LocalSignIn.IsOn(builder.Configuration)) builder.Services.AddLocalSignIn();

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

        app.MapGet("/api/usage/{month?}", async (string? month, UsageDesk desk, CancellationToken ct) => await desk.PageAsync(month, ct) is not { } page ? Results.NotFound() : Results.Ok(new
        {
            page.Month, page.Earlier, page.DaysKnown, page.Claude, page.X,
            Days = page.Days.Select(d => new { d.Date, Parts = d.Parts.Select(p => new { Service = p.Service.ToString().ToLowerInvariant(), p.What, p.Count, p.Cost }) }),
        }));
        app.MapGet("/api/spending", (Spending spending, CancellationToken ct) => spending.MonthAsync(ct));

        app.MapGet("/images/{hash:regex(^[0-9a-f]{{32}}$)}.jpg", async (string hash, IDocumentStore store, HttpContext context, CancellationToken ct) =>
        {
            if (await store.ReadBytesAsync(Documents.Image(hash), ct) is not { } image) return Results.NotFound();
            context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.Bytes(image, "image/jpeg");
        });
        app.MapGet("/images/{**rest}", () => Results.NotFound());

        app.MapAccess();
        app.MapKeys();
        app.MapReading();
        app.MapSources();
        app.MapTuning();
        app.MapGet("/api/{**rest}", () => Results.NotFound());

        app.MapFallbackToFile("index.html");
        app.Run();
    }
}
