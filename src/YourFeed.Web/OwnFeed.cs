using System.Collections.Concurrent;
using YourFeed.Core.Access;
using YourFeed.Core.Asking;
using YourFeed.Core.Importing;
using YourFeed.Core.Reading;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Channels.Sites;
using YourFeed.Channels.Sources;
using YourFeed.Storage;

namespace YourFeed.Web;

/// <summary>The storage as a whole. Only the list of people is kept outside everyone's own part.</summary>
public sealed record AllDocuments(IDocumentStore Store);

/// <summary>Everything that reads or changes a feed gets only the part of the storage and the keys of whoever sent the request.</summary>
public static class OwnFeed
{
    public static void AddOwnFeed(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped(s => Visitor.Of(s.GetRequiredService<IHttpContextAccessor>().HttpContext ?? throw new InvalidOperationException("Feeds belong to someone, so they need a request.")));
        services.AddScoped(s => User.StoreOf(s.GetRequiredService<AllDocuments>().Store, s.GetRequiredService<Visitor>().UserId));
        services.AddScoped(s => new KeysDesk(s.GetRequiredService<ISecretStore>(), s.GetRequiredService<Visitor>().UserId, s.GetRequiredService<IClaudeKeys>()));
        services.AddScoped<IClaudeApi, OwnClaude>();
        services.AddScoped<ClaudeSteps>();
        services.AddScoped<Spending>();

        services.AddScoped<ItemList>();
        services.AddScoped<StatusPage>();
        services.AddScoped<ReadingDesk>();
        services.AddScoped<AskDesk>();
        services.AddSingleton<ExplainerDesks>();
        services.AddScoped(s => s.GetRequiredService<ExplainerDesks>().Of(s.GetRequiredService<Visitor>().UserId,
            () => new ExplainerDesk(s.GetRequiredService<IDocumentStore>(), s.GetRequiredService<ClaudeSteps>())));

        services.AddScoped<SourcesDesk>();
        services.AddScoped<SubscriptionImport>();
        services.AddScoped<SuggestionDesk>();
        services.AddScoped<XDesk>();
        services.AddScoped<ArchiveDesk>();
        services.AddScoped<FeedFinder>();
        services.AddScoped<AccountFinder>();
        services.AddScoped<SiteReader>();
        services.AddScoped<Resolver>();
        services.AddScoped<SourceAdder>();
        services.AddScoped<PreferencesDesk>();
        services.AddScoped<LearnedDesk>();
        services.AddScoped<SettingsDesk>();
        services.AddScoped<UsageDesk>();
        services.AddScoped<SetupDesk>();
    }

    /// <summary>A desk knows what it is writing at the moment, so everyone keeps theirs from one request to the next.</summary>
    private sealed class ExplainerDesks
    {
        private readonly ConcurrentDictionary<string, ExplainerDesk> _desks = new();

        public ExplainerDesk Of(string userId, Func<ExplainerDesk> make) => _desks.GetOrAdd(userId, _ => make());
    }
}
