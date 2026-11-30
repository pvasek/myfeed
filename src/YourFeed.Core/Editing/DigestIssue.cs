using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using YourFeed.Storage;

namespace YourFeed.Core.Editing;

/// <summary>What an issue of a digest points to: pages, by their link key, and people, by their X handle.</summary>
public sealed partial record DigestIssue(IReadOnlyList<string> Links, IReadOnlyList<string> Handles)
{
    private static readonly string[] NotPages = ["x.com", "twitter.com", "reddit.com", "discord.com", "discord.gg", "t.co"];

    public static DigestIssue Read(string html, Uri address)
    {
        var (links, handles) = (new List<string>(), new List<string>());
        foreach (var anchor in new HtmlParser().ParseDocument(html).QuerySelectorAll("a[href]"))
        {
            if (PlainText.WebLink(anchor.GetAttribute("href"), address) is not { } link) continue;
            var uri = new Uri(link);
            var host = uri.Host.StartsWith("www.", StringComparison.Ordinal) ? uri.Host[4..] : uri.Host;
            if (host is "x.com" or "twitter.com")
            {
                if (Handle().Match(uri.AbsolutePath) is { Success: true } m && m.Groups[1].Value != "i") handles.Add(m.Groups[1].Value.ToLowerInvariant());
            }
            else if (!NotPages.Contains(host) && uri.Host != address.Host && uri.AbsolutePath.Length > 1)
            {
                links.Add(Joining.LinkKey(link)!);
            }
        }
        return new DigestIssue([.. links.Distinct()], [.. handles.Distinct()]);
    }

    [GeneratedRegex("^/([A-Za-z0-9_]{1,15})(?:/|$)")]
    private static partial Regex Handle();
}

/// <summary>How many recent issues point to a page.</summary>
public sealed class DigestMentions(IReadOnlyDictionary<string, int> byLink)
{
    private const int Days = 7;

    public static async Task<DigestMentions> LoadAsync(IDocumentStore store, DateTimeOffset now, CancellationToken ct)
    {
        var counts = new Dictionary<string, int>();
        var since = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-Days);
        foreach (var name in await store.ListAsync(Documents.DigestsFolder, ct))
        {
            if (Documents.DigestDay(name) is not { } day || day < since) continue;
            foreach (var link in (await store.ReadAsync<DigestIssue>(name, ct))!.Value.Links.Distinct()) counts[link] = counts.GetValueOrDefault(link) + 1;
        }
        return new DigestMentions(counts);
    }

    public IEnumerable<KeyValuePair<string, int>> All => byLink;

    /// <summary>For a page that is known under several links, the most any of them has.</summary>
    public int Of(IEnumerable<Item> items) => items.Select(i => Joining.LinkKey(i.Link)).OfType<string>().Select(l => byLink.GetValueOrDefault(l)).DefaultIfEmpty().Max();
}

/// <summary>Mentions by story, for the front page.</summary>
public sealed record StoryMentions(IReadOnlyDictionary<string, int> Stories)
{
    public static readonly StoryMentions Empty = new(new Dictionary<string, int>());
}
