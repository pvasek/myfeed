using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using YourFeed.Channels.Social;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Channels.Sources;

/// <summary>
/// Looks for the person behind an X handle in other places. Without X there is no profile to start from, so it looks under
/// the same handle, at sites the owner gives, and at sites Claude thinks of. Everything is checked, and each finding says how
/// certain it is.
/// </summary>
public sealed partial class Resolver(IWebFetcher web, IDocumentStore store, ClaudeSteps claude, IReadOnlyList<string> instances)
{
    public static readonly IReadOnlyList<string> KnownInstances =
        ["mastodon.social", "hachyderm.io", "fosstodon.org", "sigmoid.social", "mas.to", "dotnet.social", "mastodon.online", "infosec.exchange"];

    private const int SitesAtMost = 5;

    private const string Instructions = """
        The data is the X (Twitter) handle of a person or organisation. If you know whose it is, give their name and up to five
        sites of their own where they publish: a blog, a newsletter, a podcast or a news page. Give full addresses. Leave out
        social networks and pages about them by others. If you are not sure who it is, give an empty name and no sites.
        """;

    private static readonly System.Text.Json.JsonElement AnswerSchema = Schema.Of(("name", Schema.Text), ("sites", Schema.ListOf(Schema.Text)));

    public async Task<IReadOnlyList<Suggestion>> ResolveAsync(string handle, string? site = null, bool askClaude = true, CancellationToken ct = default)
    {
        handle = handle.TrimStart('@');
        if (!SuggestionDesk.IsHandle(handle)) return [];

        var found = new Found(handle);
        var name = ""; // who Claude knows by this handle
        var hosts = new HashSet<string>(); // the person's own, beyond doubt
        if (site is not null && FeedFinder.AddressOf(site) is { } given)
        {
            await SiteAsync(given, "the site you gave", _ => true, found, ct);
            hosts.Add(given.Host);
        }
        else if (askClaude)
        {
            (name, var guesses) = await GuessesAsync(handle, ct);
            foreach (var guess in guesses)
                await SiteAsync(guess, "a site Claude suggested, which is a guess", page => LinksToX(page, handle), found, ct);
        }
        await BlueskyAsync(handle, name, found, ct);
        await MastodonAsync(handle, name, hosts, found, ct);
        return await ChosenAsync(found, ct);
    }

    private async Task<(string Name, IReadOnlyList<Uri> Sites)> GuessesAsync(string handle, CancellationToken ct)
    {
        try
        {
            var answer = await claude.AskAsync<Answer>(Step.Resolve, Instructions, new { handle }, AnswerSchema, ct);
            return (answer.Name, [.. answer.Sites.Select(FeedFinder.AddressOf).OfType<Uri>().Distinct().Take(SitesAtMost)]);
        }
        catch (ClaudeFailedException)
        {
            return ("", []); // the direct lookups don't need it
        }
    }

    /// <summary>The feeds of a site, and the accounts it links to.</summary>
    private async Task SiteAsync(Uri site, string what, Func<IDocument, bool> isTheirs, Found found, CancellationToken ct)
    {
        IDocument page;
        IReadOnlyList<FoundFeed> feeds;
        try
        {
            var response = await web.FetchAsync(new SourceRequest(site), ct);
            page = await new HtmlParser().ParseDocumentAsync(Encoding.UTF8.GetString(response.Body), ct);
            feeds = (await new FeedFinder(web, store).PreviewAsync(site.AbsoluteUri, ct)).Feeds;
        }
        catch (FetchException)
        {
            return;
        }
        var strong = isTheirs(page);
        var evidence = strong && what.Contains("guess") ? "a site that links to this X account" : what;
        foreach (var feed in feeds.Where(f => FeedFinder.IsWriting(f.Address)))
            found.Add(ChannelKind.Feed, feed.Address, feed.Title, "The feed of " + evidence + ".", strong, feed.Latest.Select(e => e.Published).Max());

        foreach (var anchor in page.QuerySelectorAll("a[href]"))
        {
            if (PlainText.WebLink(anchor.GetAttribute("href"), site) is not { } link) continue;
            if (BlueskyProfile().Match(link) is { Success: true } b)
                await AccountAsync(await new Profiles(web).BlueskyAsync(b.Groups[1].Value, ct), ChannelKind.Bluesky, "Linked from " + evidence + ".", strong, found, ct);
            // Many pages link to accounts of others, so only a link that says "this is me" counts.
            else if (anchor.GetAttribute("rel")?.Split(' ').Contains("me") == true && MastodonProfile().Match(link) is { Success: true } m)
                await AccountAsync(await new Profiles(web).MastodonAsync(m.Groups[1].Value, m.Groups[2].Value, ct), ChannelKind.Mastodon, "Linked from " + evidence + ".", strong, found, ct);
        }
    }

    private async Task BlueskyAsync(string handle, string name, Found found, CancellationToken ct)
    {
        var profiles = new Profiles(web);
        var names = new[] { handle.ToLowerInvariant().Replace('_', '-').Trim('-'), handle.ToLowerInvariant().Replace("_", "") }.Where(n => n != "").Distinct().ToList();
        var candidates = new List<Profile>(await profiles.SearchBlueskyAsync(handle, ct));
        foreach (var n in names)
            if (await profiles.BlueskyAsync(n + ".bsky.social", ct) is { } profile) candidates.Add(profile);

        foreach (var profile in candidates.DistinctBy(p => p.Address))
        {
            var isSame = names.Contains(BlueskyReader.HandleOf(profile.Address).Split('.')[0].ToLowerInvariant());
            if (NamesX(profile.Description, handle)) await AccountAsync(profile, ChannelKind.Bluesky, "Its description names this X account.", true, found, ct);
            else if (isSame) await SameHandleAsync(profile, ChannelKind.Bluesky, name, found, ct);
        }
        if (await profiles.BlueskyAsync(names[0] + ".xmirror.bot", ct) is { } mirror)
            await AccountAsync(mirror, ChannelKind.Bluesky, "An unofficial mirror: someone else copies the posts from X.", false, found, ct, isMirror: true);
    }

    private async Task MastodonAsync(string handle, string name, HashSet<string> hosts, Found found, CancellationToken ct)
    {
        var accounts = await Task.WhenAll(instances.Select(async i => await new Profiles(web).MastodonAsync(i, handle, ct)));
        foreach (var profile in accounts.OfType<Profile>())
        {
            var verified = profile.VerifiedLinks.Any(v => hosts.Any(h => v.Contains("//" + h, StringComparison.OrdinalIgnoreCase)));
            if (verified) await AccountAsync(profile, ChannelKind.Mastodon, "It has a verified link to the site.", true, found, ct);
            else if (NamesX(profile.Description, handle)) await AccountAsync(profile, ChannelKind.Mastodon, "Its description names this X account.", true, found, ct);
            else await SameHandleAsync(profile, ChannelKind.Mastodon, name, found, ct);
        }
    }

    /// <summary>The same handle alone may be a coincidence. Together with the same name it hardly is.</summary>
    private Task SameHandleAsync(Profile profile, ChannelKind kind, string name, Found found, CancellationToken ct) => IsSameName(profile.Name, name)
        ? AccountAsync(profile, kind, $"It has the same handle, and the name of the person behind it, {name}.", true, found, ct)
        : AccountAsync(profile, kind, "It has the same handle, which may be a coincidence.", false, found, ct);

    /// <summary>Whether a profile shows a full name. Emoji, accents and what else is written around it don't matter.</summary>
    private static bool IsSameName(string shown, string name)
    {
        static string Words(string text) => string.Join(' ', NoLetters().Split(string.Concat(text.Normalize(NormalizationForm.FormD)
            .Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant()).Where(w => w != ""));
        var (a, b) = (Words(shown), Words(name));
        return b.Contains(' ') && $" {a} ".Contains($" {b} ", StringComparison.Ordinal);
    }

    /// <summary>An account that has never posted isn't worth a decision.</summary>
    private async Task AccountAsync(Profile? profile, ChannelKind kind, string evidence, bool strong, Found found, CancellationToken ct, bool isMirror = false)
    {
        if (profile is null || found.Has(kind, profile.Address, strong)) return;
        try
        {
            var last = (await new AccountFinder(web, store).ReadAsync(kind, profile.Address, ct)).Select(e => e.Published).Max();
            if (last is not null) found.Add(kind, profile.Address, $"{profile.Name} · {(isMirror ? "X mirror" : kind)}", evidence, strong, last, isMirror);
        }
        catch (FetchException) { }
    }

    private async Task<IReadOnlyList<Suggestion>> ChosenAsync(Found found, CancellationToken ct)
    {
        var rejected = (await store.ReadAsync<Rejections>(Documents.Rejections, ct))?.Value ?? Rejections.Empty;
        var known = (await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty;
        return [.. found.All
            .Where(s => known.Find(s.Kind, s.Address) is null && !rejected.Has(s.Handle, s.Kind, s.Address))
            .OrderByDescending(s => s.IsStrong).ThenByDescending(s => s.LastPost)];
    }

    private static bool NamesX(string text, string handle) =>
        Regex.IsMatch(text, $@"(?:\bx|twitter)\.com/@?{Regex.Escape(handle)}(?![A-Za-z0-9_])", RegexOptions.IgnoreCase);

    /// <summary>The page links to this X account and to no other. A page shared by many people proves nothing about one of them.</summary>
    private static bool LinksToX(IDocument page, string handle)
    {
        var linked = page.QuerySelectorAll("a[href]").Select(a => XProfile().Match(a.GetAttribute("href")!)).Where(m => m.Success)
            .Select(m => m.Groups[1].Value).Where(SuggestionDesk.IsHandle).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return linked.Count == 1 && string.Equals(linked[0], handle, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What has been found so far. Stronger evidence for the same channel replaces weaker.</summary>
    private sealed class Found(string handle)
    {
        private readonly Dictionary<string, Suggestion> _byId = [];

        public IEnumerable<Suggestion> All => _byId.Values;

        public bool Has(ChannelKind kind, string address, bool strong) =>
            _byId.TryGetValue(Channel.IdFor(kind, address), out var known) && (known.IsStrong || !strong);

        public void Add(ChannelKind kind, string address, string title, string evidence, bool strong, DateTimeOffset? last, bool isMirror = false)
        {
            if (Has(kind, address, strong)) return;
            var channel = Channel.IdFor(kind, address);
            _byId[channel] = new Suggestion(Suggestion.IdFor(handle, channel), handle, kind, address, title, evidence, strong) { LastPost = last, IsMirror = isMirror };
        }
    }

    private sealed record Answer(string Name, List<string> Sites);

    [GeneratedRegex(@"^(?:https?:)?//(?:www\.|mobile\.)?(?:x|twitter)\.com/@?([A-Za-z0-9_]{1,15})(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex XProfile();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NoLetters();

    [GeneratedRegex(@"^https?://bsky\.app/profile/([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)/?$")]
    private static partial Regex BlueskyProfile();

    [GeneratedRegex(@"^https://([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)/@([A-Za-z0-9_.-]+)/?$")]
    private static partial Regex MastodonProfile();
}

/// <summary>Looks up handles that were pasted as a list, some in every run.</summary>
public sealed class ResolveStage(Resolver resolver, SuggestionDesk desk, bool hasXToken)
{
    private const int PerRun = 20;

    public async Task RunAsync(CancellationToken ct = default)
    {
        foreach (var handle in (await desk.QueueAsync(ct)).Take(PerRun))
        {
            await desk.TakeAsync(await resolver.ResolveAsync(handle, ct: ct), hasXToken, ct);
            // Only then, so that an interrupted run looks it up again.
            await desk.DequeueAsync(handle, ct);
        }
    }
}
