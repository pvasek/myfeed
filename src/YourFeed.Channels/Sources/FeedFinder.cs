using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Channels.Sources;

public sealed record Preview(IReadOnlyList<FoundFeed> Feeds);

public sealed record FoundFeed(string Address, string Title, IReadOnlyList<Entry> Latest, bool IsFollowed);

/// <summary>Finds the feeds behind an address a person typed.</summary>
public sealed partial class FeedFinder(IWebFetcher web, IDocumentStore store)
{
    private const int Shown = 5;
    private static readonly string[] UsualPlaces = ["/feed", "/rss.xml", "/feed.xml", "/atom.xml", "/index.xml"];
    private static readonly string[] FeedTypes = ["application/rss+xml", "application/atom+xml", "application/feed+json", "application/json"];

    /// <exception cref="FetchException">When the address can't be read, with the reason.</exception>
    public async Task<Preview> PreviewAsync(string typed, CancellationToken ct = default)
    {
        var address = AddressOf(typed) ?? throw new FetchException("That is not a web address.");
        var response = await web.FetchAsync(new SourceRequest(address), ct);
        if (FeedParser.TryRead(response.Body, response.Address) is { } feed) return new Preview([await FoundAsync(address, feed, ct)]);

        var hinted = HintsIn(Encoding.UTF8.GetString(response.Body), response.Address);
        var feeds = await ReadableAsync(hinted, int.MaxValue, ct);
        if (feeds.Count == 0) feeds = await ReadableAsync(UsualPlaces.Select(p => new Uri(response.Address, p)), 1, ct);
        return new Preview(feeds);
    }

    /// <summary>Whether a feed is what someone writes, rather than comments, jobs or events.</summary>
    public static bool IsWriting(string address) => !NotWriting().IsMatch(new Uri(address).AbsolutePath);

    /// <summary>The web address behind what was typed, with or without its scheme.</summary>
    public static Uri? AddressOf(string typed)
    {
        var text = typed.Trim();
        if (text == "" || text.Contains(' ')) return null;
        var link = PlainText.WebLink(text.Contains("://") ? text : "https://" + text);
        return link is not null && new Uri(link) is var uri && uri.Host.Contains('.') ? uri : null;
    }

    public static IReadOnlyList<Uri> HintsIn(string html, Uri address) =>
        [.. new HtmlParser().ParseDocument(html).QuerySelectorAll("link[rel~=alternate]")
            .Where(l => FeedTypes.Contains(l.GetAttribute("type")?.Trim().ToLowerInvariant()))
            .Select(l => PlainText.WebLink(l.GetAttribute("href"), address)).OfType<string>().Distinct().Take(10).Select(l => new Uri(l))];

    private async Task<List<FoundFeed>> ReadableAsync(IEnumerable<Uri> places, int atMost, CancellationToken ct)
    {
        var feeds = new List<FoundFeed>();
        foreach (var place in places)
        {
            try
            {
                var response = await web.FetchAsync(new SourceRequest(place), ct);
                if (FeedParser.TryRead(response.Body, response.Address) is { } feed) feeds.Add(await FoundAsync(place, feed, ct));
            }
            catch (FetchException) { } // not there
            if (feeds.Count >= atMost) break;
        }
        return feeds;
    }

    private async Task<FoundFeed> FoundAsync(Uri address, Feed feed, CancellationToken ct)
    {
        var channels = (await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty;
        return new FoundFeed(address.AbsoluteUri, feed.Title == "" ? address.Host : feed.Title, [.. feed.Entries.Take(Shown)],
            channels.Find(ChannelKind.Feed, address.AbsoluteUri)?.State == ChannelState.Active);
    }

    [GeneratedRegex(@"/(comments|jobs|careers|events)(/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex NotWriting();
}
