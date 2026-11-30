using System.Text;
using System.Text.RegularExpressions;

namespace YourFeed.Core.Editing;

/// <summary>Items about the same page. The lead is an article rather than a post, and the earliest of them.</summary>
public sealed record JoinedItem(Item Lead, IReadOnlyList<Item> Others)
{
    /// <summary>An item collected before, about the same page.</summary>
    public string? EarlierItem { get; init; }

    public IEnumerable<Item> All => [Lead, .. Others];
}

/// <summary>Which item first had a link, for the last 60 days.</summary>
public sealed record LinkIndex(IReadOnlyDictionary<string, LinkIndex.Entry> Links)
{
    public sealed record Entry(string ItemId, DateTimeOffset Collected);

    public static readonly LinkIndex Empty = new(new Dictionary<string, Entry>());
}

/// <summary>Finds items that are certainly about the same thing. Anything less certain is left to grouping.</summary>
public static partial class Joining
{
    private static readonly TimeSpan Remember = TimeSpan.FromDays(60);
    private static readonly TimeSpan SameTitleWithin = TimeSpan.FromDays(3);
    private static readonly TimeSpan SamePostWithin = TimeSpan.FromHours(24);
    private const int TitleLength = 15;
    private const int PostLength = 30;

    private static readonly HashSet<string> Tracking = new(StringComparer.OrdinalIgnoreCase)
        { "fbclid", "gclid", "dclid", "msclkid", "mc_cid", "mc_eid", "igshid", "ref", "ref_src", "source", "cmpid", "_hsenc", "_hsmi", "trk" };

    public static (IReadOnlyList<JoinedItem> Items, LinkIndex Index) Join(
        IReadOnlyCollection<Item> items, LinkIndex earlier, Func<string, string>? personOf = null)
    {
        var said = new List<(string Person, string Words, Item Item, List<Item> Group)>();
        var groups = new List<List<Item>>();
        var byLink = new Dictionary<string, List<Item>>();
        var byTitle = new Dictionary<string, List<Item>>();
        foreach (var item in items.OrderBy(i => i.Published).ThenBy(i => i.Id, StringComparer.Ordinal))
        {
            var (link, title) = (LinkKey(item.Link), TitleKey(item));
            var group = (link is not null ? byLink.GetValueOrDefault(link) : null)
                ?? (title is not null && byTitle.GetValueOrDefault(title) is { } same && item.Published - same[0].Published <= SameTitleWithin ? same : null);
            var (person, words) = (personOf?.Invoke(item.ChannelId) ?? item.ChannelId, item.IsPost ? Words(item.Excerpt) : "");
            if (words.Length >= PostLength)
                group ??= said.FirstOrDefault(s => s.Person == person && item.Published - s.Item.Published <= SamePostWithin && IsSame(s.Words, words)).Group;
            if (group is null) groups.Add(group = []);
            group.Add(item);
            if (words.Length >= PostLength) said.Add((person, words, item, group));
            if (link is not null) byLink.TryAdd(link, group);
            if (title is not null) byTitle[title] = group;
        }

        var now = items.Select(i => i.Collected).DefaultIfEmpty().Max();
        var index = earlier.Links.Where(l => l.Value.Collected > now - Remember).ToDictionary();
        var joined = groups.Select(group =>
        {
            var lead = group.FirstOrDefault(i => !i.IsPost) ?? group[0];
            var ids = group.Select(i => i.Id).ToHashSet();
            var known = group.Select(i => LinkKey(i.Link)).OfType<string>()
                .Select(l => index.GetValueOrDefault(l)).FirstOrDefault(e => e is not null && !ids.Contains(e.ItemId));
            return new JoinedItem(lead, [.. group.Where(i => i != lead)]) { EarlierItem = known?.ItemId };
        }).ToList();

        foreach (var group in joined)
            foreach (var link in group.All.Select(i => LinkKey(i.Link)).OfType<string>())
                if (group.All.Max(i => i.Collected) > now - Remember) index.TryAdd(link, new LinkIndex.Entry(group.EarlierItem ?? group.Lead.Id, group.Lead.Collected));
        return (joined, new LinkIndex(index));
    }

    // One network may cut a post short, or add its link at the end.
    private static bool IsSame(string one, string other) => one.Length <= other.Length ? other.StartsWith(one, StringComparison.Ordinal) : one.StartsWith(other, StringComparison.Ordinal);

    private static string Words(string text) =>
        NotLetters().Replace(Address().Replace(text.Normalize(NormalizationForm.FormKC), " ").ToLowerInvariant(), " ").TrimEnd('.', ' ').Trim();

    /// <summary>Equal for the same article in several feeds. A post is always somebody's own.</summary>
    public static string ArticleKey(string id, string title, string? link, bool isPost) => isPost || LinkKey(link) is not { } key ? id : key + "\n" + Words(title);

    /// <summary>Equal for addresses of the same page.</summary>
    public static string? LinkKey(string? link)
    {
        if (link is null || !Uri.TryCreate(link, UriKind.Absolute, out var uri)) return null;
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Split('=')[0] is var name && !Tracking.Contains(name) && !name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);
        return WebAddress.Key(new UriBuilder(uri) { Query = string.Join('&', query) }.Uri.AbsoluteUri);
    }

    private static string? TitleKey(Item item)
    {
        if (item.Link is null || item.IsPost) return null;
        var title = NotLetters().Replace(item.Title.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), " ").Trim();
        return title.Length < TitleLength ? null : new Uri(item.Link).Host.ToLowerInvariant() + "\n" + title;
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex Address();

    [GeneratedRegex(@"[^\p{L}\p{N}.]+")]
    private static partial Regex NotLetters();
}
