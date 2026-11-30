using AngleSharp.Html.Parser;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;

namespace YourFeed.Channels.Social;

/// <summary>Reads a Mastodon account through its instance's public API, or through its feed when that is refused.</summary>
public sealed class MastodonReader(IWebFetcher web) : IChannelReader
{
    public ChannelKind Kind => ChannelKind.Mastodon;

    public async Task<FetchResult> FetchAsync(Channel channel, FetchCursor since, CancellationToken ct = default)
    {
        var address = new Uri(channel.Address);
        var (instance, user) = (address.Host, address.Segments[^1].Trim('/').TrimStart('@'));
        try
        {
            return new FetchResult(Posts.ToEntries(await ThroughApiAsync(instance, user, ct)), since);
        }
        catch (FetchException)
        {
            // Looking an account up is documented as needing a token, so some instances refuse it.
            var feed = await web.FetchAsync(new SourceRequest(new Uri($"https://{instance}/@{user}.rss")), ct);
            return new FetchResult(Posts.ToEntries(FeedParser.Parse(feed.Body, feed.Address).Select(e =>
                new Post(e.SourceId, e.SourceId, e.Excerpt == "" ? e.Title : e.Excerpt, e.Published, e.Link ?? e.SourceId)
                { Image = e.Image, Link = LinkIn(e.Html ?? "", instance) })), since);
        }
    }

    private async Task<IEnumerable<Post>> ThroughApiAsync(string instance, string user, CancellationToken ct)
    {
        async Task<T> Get<T>(string path) where T : class =>
            JsonAnswer.Read<T>((await web.FetchAsync(new SourceRequest(new Uri($"https://{instance}/api/v1/accounts/{path}")), ct)).Body)
            ?? throw new FetchException("Mastodon's answer could not be read.");

        var id = (await Get<Account>($"lookup?acct={Uri.EscapeDataString(user)}")).id;
        if (id is null || !id.All(char.IsAsciiLetterOrDigit)) throw new FetchException("Mastodon's answer could not be read.");
        var statuses = (await Get<List<Status>>($"{id}/statuses?exclude_replies=true&exclude_reblogs=true&limit=40"))
            .Where(s => s.reblog is null && s.id is not null && (s.in_reply_to_id is null || s.in_reply_to_account_id == (s.account?.id ?? id))).ToList();

        var parents = statuses.ToDictionary(s => s.id!, s => s.in_reply_to_id);
        string RootOf(string status)
        {
            for (var steps = 0; steps < 100 && parents.GetValueOrDefault(status) is { } parent; steps++) status = parent;
            return status;
        }
        return statuses.Select(s => new Post(s.id!, RootOf(s.id!), TextOf(s.content), s.created_at?.ToUniversalTime(), PlainText.WebLink(s.url) ?? $"https://{instance}/@{user}/{s.id}")
        {
            Link = External(s.card?.url, instance) ?? LinkIn(s.content ?? "", instance), LinkTitle = s.card?.title,
            Image = PlainText.WebLink(s.media_attachments?.FirstOrDefault(m => m.type == "image")?.url ?? s.card?.image),
        });
    }

    private static string TextOf(string? html) => PlainText.FromHtml(html);

    private static string? LinkIn(string html, string instance) =>
        new HtmlParser().ParseDocument(html).QuerySelectorAll("a[href]")
            .Where(a => !a.ClassList.Contains("mention") && !a.ClassList.Contains("hashtag"))
            .Select(a => External(a.GetAttribute("href"), instance)).FirstOrDefault(l => l is not null);

    private static string? External(string? link, string instance) => PlainText.WebLink(link) is { } l && new Uri(l).Host != instance ? l : null;

    private sealed record Account(string? id);
    private sealed record Status(string? id, DateTimeOffset? created_at, string? content, string? url, string? in_reply_to_id, string? in_reply_to_account_id,
        object? reblog, Account? account, Card? card, List<Media>? media_attachments);
    private sealed record Card(string? url, string? title, string? image);
    private sealed record Media(string? type, string? url);
}
