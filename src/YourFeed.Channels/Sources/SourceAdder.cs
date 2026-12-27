using YourFeed.Channels.Sites;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Channels.Sources;

/// <summary>What came of something that was typed.</summary>
/// <param name="Kind">What it was.</param>
public sealed record Added(ChannelKind Kind)
{
    /// <summary>The feeds, the site or the account. A single one is followed already, and of several the reader chooses.</summary>
    public IReadOnlyList<FoundFeed> Found { get; init; } = [];

    /// <summary>People who are read on X from now on.</summary>
    public IReadOnlyList<string> Handles { get; init; } = [];

    /// <summary>Words between the handles that are none.</summary>
    public IReadOnlyList<string> Ignored { get; init; } = [];

    /// <summary>Other places of the person that were found and are followed as well.</summary>
    public IReadOnlyList<Suggestion> Also { get; init; } = [];

    /// <summary>How many more may be theirs, which the reader decides.</summary>
    public int ToDecide { get; init; }
}

/// <summary>Takes whatever the reader types, finds out what it is, and follows it.</summary>
public sealed class SourceAdder(FeedFinder feeds, AccountFinder accounts, SiteReader sites, Resolver resolver, SourcesDesk desk, SuggestionDesk suggestions, XDesk x, IDocumentStore store)
{
    private const int ShownOfSite = 20;

    /// <exception cref="FetchException">When it is nothing that can be followed, with the reason.</exception>
    public async Task<Added> AddAsync(string typed, bool hasXToken, CancellationToken ct = default)
    {
        var text = typed.Trim();
        var (handles, others) = SuggestionDesk.Read(text);
        if (handles.Count > 0) return await PeopleAsync(text, handles, others, hasXToken, ct);
        if (others.Count > 1) throw new FetchException("Give one address at a time. Only X handles can be many at once.");

        if (await accounts.NetworkOfAsync(text, ct) is { } network) return await FollowedAsync(network, [await accounts.PreviewAsync(network, text, ct)], ct);

        var address = FeedFinder.AddressOf(text) ?? throw new FetchException("That is neither a web address nor an X handle.");
        if (address.Host is "x.com" or "twitter.com" or "www.x.com" or "www.twitter.com") throw new FetchException("That page on X is nobody’s profile. Give a handle such as @name.");
        var found = Different((await feeds.PreviewAsync(text, ct)).Feeds);
        return found.Count > 0 ? await FollowedAsync(ChannelKind.Feed, found, ct) : await FollowedAsync(ChannelKind.Site, [await SiteAsync(address, ct)], ct);
    }

    private async Task<Added> PeopleAsync(string text, IReadOnlyList<string> handles, IReadOnlyList<string> others, bool hasXToken, CancellationToken ct)
    {
        // A sentence consists of words that could all be handles, and each person costs money.
        if (handles.Count > 1 && text.IndexOfAny(['@', ',', ';', '\n', '\t', '/']) < 0) throw new FetchException("Put an @ before each X handle, such as @one @two.");

        var added = await x.AddAsync(string.Join(' ', handles), ct);
        var answer = new Added(ChannelKind.X) { Handles = added, Ignored = others };
        if (added.Count != 1)
        {
            if (added.Count > 0) await suggestions.EnqueueAsync(added, ct);
            return answer;
        }
        var (followed, waiting) = await suggestions.TakeAsync(await resolver.ResolveAsync(added[0], ct: ct), hasXToken, ct);
        return answer with { Also = followed, ToDecide = waiting.Count };
    }

    private async Task<Added> FollowedAsync(ChannelKind kind, IReadOnlyList<FoundFeed> found, CancellationToken ct)
    {
        if (found is [{ IsFollowed: false } one]) await desk.AddAsync(new NewChannel(kind, one.Address, one.Title), ct);
        return new Added(kind) { Found = found };
    }

    /// <summary>Without comments and the like, and without the same posts in another format.</summary>
    private static IReadOnlyList<FoundFeed> Different(IReadOnlyList<FoundFeed> feeds)
    {
        var writing = feeds.Where(f => FeedFinder.IsWriting(f.Address)).ToList();
        return [.. (writing.Count > 0 ? writing : feeds).DistinctBy(f => f.Latest.Count == 0 ? f.Address : string.Join('\n', f.Latest.Select(e => e.Link ?? e.Title)))];
    }

    private async Task<FoundFeed> SiteAsync(Uri address, CancellationToken ct)
    {
        IReadOnlyList<Entry> posts;
        try { posts = await sites.PostsAsync(address, ct); }
        catch (FetchException e) { throw new FetchException("It has no feed, and its page can’t be read as a list of articles. " + e.Message, e); }
        var channels = (await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty;
        return new FoundFeed(address.AbsoluteUri, address.Host, [.. posts.Take(ShownOfSite)], channels.Find(ChannelKind.Site, address.AbsoluteUri)?.State == ChannelState.Active);
    }
}
