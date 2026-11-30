using System.Text.Json;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;

namespace YourFeed.Channels.Social;

/// <summary>Reads a Bluesky account through the network's public API, without a key.</summary>
public sealed class BlueskyReader(IWebFetcher web) : IChannelReader
{
    private const string Api = "https://public.api.bsky.app/xrpc/";

    public ChannelKind Kind => ChannelKind.Bluesky;

    /// <summary>The handle behind a profile's address.</summary>
    public static string HandleOf(string address) => new Uri(address).Segments[^1].Trim('/');

    public async Task<FetchResult> FetchAsync(Channel channel, FetchCursor since, CancellationToken ct = default)
    {
        var handle = Uri.EscapeDataString(HandleOf(channel.Address));
        var response = await web.FetchAsync(new SourceRequest(new Uri($"{Api}app.bsky.feed.getAuthorFeed?actor={handle}&limit=50&filter=posts_and_author_threads")), ct);
        var feed = JsonAnswer.Read<Feed>(response.Body);
        if (feed?.feed is null) throw new FetchException("Bluesky's answer could not be read.");
        return new FetchResult(Posts.ToEntries(feed.feed.Select(PostOf).OfType<Post>()), since);
    }

    private static Post? PostOf(FeedItem item)
    {
        if (item.reason is not null || item.post is not { uri: not null, author: not null, record: not null } post) return null;
        var root = post.record.reply?.root?.uri;
        // A thread of one's own is kept, a reply to someone else is not.
        if (root is not null && !root.StartsWith($"at://{post.author.did}/", StringComparison.Ordinal)) return null;

        var link = new[] { post.embed?.external?.uri, post.embed?.media?.external?.uri }
            .Concat((post.record.facets ?? []).SelectMany(f => f.features ?? []).Select(f => f.uri))
            .Select(l => PlainText.WebLink(l)).FirstOrDefault(l => l is not null && new Uri(l).Host is not ("bsky.app" or "go.bsky.app"));
        return new Post(post.uri, root ?? post.uri, post.record.text ?? "", DateTimeOffset.TryParse(post.record.createdAt, out var at) ? at.ToUniversalTime() : null,
            $"https://bsky.app/profile/{post.author.handle}/post/{post.uri.Split('/')[^1]}")
        {
            Link = link, LinkTitle = post.embed?.external?.title,
            Image = PlainText.WebLink(post.embed?.images?.FirstOrDefault()?.fullsize ?? post.embed?.external?.thumb ?? post.embed?.thumbnail),
        };
    }

    private sealed record Feed(List<FeedItem>? feed);
    private sealed record FeedItem(PostView? post, JsonElement? reason);
    private sealed record PostView(string? uri, Author? author, Record? record, Embed? embed);
    private sealed record Author(string? did, string? handle);
    private sealed record Record(string? text, string? createdAt, Reply? reply, List<Facet>? facets);
    private sealed record Reply(Ref? root);
    private sealed record Ref(string? uri);
    private sealed record Facet(List<Feature>? features);
    private sealed record Feature(string? uri);
    private sealed record Embed(External? external, List<Picture>? images, Embed? media, string? thumbnail);
    private sealed record External(string? uri, string? title, string? thumb);
    private sealed record Picture(string? fullsize);
}
