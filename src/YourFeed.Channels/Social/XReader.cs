using System.Globalization;
using System.Net;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Channels.Social;

/// <summary>
/// Reads the people in the settings through X's own API. Every post costs money, so only what is new is asked for, one
/// person at a time, and never more than the limits allow.
/// </summary>
public sealed class XReader(IWebFetcher web, IDocumentStore store, TimeProvider clock, string? token) : IChannelReader
{
    private const string Api = "https://api.x.com/2/";
    private const int AccountsAtOnce = 100;
    private static readonly TimeSpan FirstRead = TimeSpan.FromDays(1), LongestGap = TimeSpan.FromDays(3), LookAgain = TimeSpan.FromDays(30);
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(1); // for posts that X lists a little late

    private readonly SemaphoreSlim _one = new(1);
    private readonly XDesk _desk = new(store, clock);
    private FetchException? _refused;

    /// <summary>The account behind each handle in small letters. One without an ID wasn't there.</summary>
    private sealed record Accounts(IReadOnlyDictionary<string, Account> ByHandle);
    private sealed record Account(string? Id, DateTimeOffset At);

    public ChannelKind Kind => ChannelKind.X;

    /// <summary>Nothing for an empty setting, or the placeholder.</summary>
    public static string? TokenOf(string? setting) => setting?.Trim() is { Length: > 0 } t && !t.StartsWith('<') ? t : null;

    /// <summary>Nothing without a token.</summary>
    public static async Task<IReadOnlyList<Channel>> ChannelsAsync(IDocumentStore store, string? token, CancellationToken ct = default)
    {
        if (token is null) return [];
        var people = ((await store.ReadAsync<PeopleList>(Documents.People, ct))?.Value ?? PeopleList.Empty).People.ToDictionary(p => p.Id);
        return [.. ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).X.Handles
            .Select(h => XChannel.For(people.GetValueOrDefault(Person.IdFor(h)) ?? new Person(Person.IdFor(h), h, h))).OfType<Channel>()];
    }

    public async Task<FetchResult> FetchAsync(Channel channel, FetchCursor since, CancellationToken ct = default)
    {
        var handle = new Uri(channel.Address).Segments[^1];
        await _one.WaitAsync(ct);
        try
        {
            if (_refused is not null) throw _refused;
            var nothing = new FetchResult([], since, Unchanged: true);
            if (await AccountAsync(handle, ct) is not { } account) return nothing;
            if (account.Id is null) throw new FetchException("X has no account with this handle.");

            var now = clock.GetUtcNow();
            var page = await _desk.GetAsync(ct);
            var today = (await _desk.ReadsAsync(ct)).Where(r => r.At.UtcDateTime.Date == now.UtcDateTime.Date && Same(r.Handle, handle)).Sum(r => r.Count);
            var most = (int)Math.Min(page.PerDay - today, (page.MonthlyLimit - page.Spent) / XDesk.PostPrice);
            if (most < XDesk.LeastPosts) return nothing;

            // The cursor holds the time up to which this person has been read.
            var from = DateTimeOffset.TryParse(since.LastModified, CultureInfo.InvariantCulture, out var last) ? last - Overlap : now - FirstRead;
            if (from < now - LongestGap) from = now - LongestGap;
            var answer = await GetAsync<Timeline>($"users/{Uri.EscapeDataString(account.Id)}/tweets?max_results={Math.Min(most, 100)}&exclude=replies,retweets" +
                $"&tweet.fields=created_at,entities,note_tweet&start_time={from.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss'Z'}", ct);
            if (answer.data is null && answer.errors is { Count: > 0 }) throw new FetchException("X doesn’t show the posts of this account.");
            var posts = answer.data ?? [];
            await _desk.RecordAsync(handle, posts.Count, XDesk.PostPrice, ct);
            return new FetchResult(Posts.ToEntries(posts.Select(p => PostOf(p, handle)).OfType<Post>()), new FetchCursor(LastModified: now.ToString("O", CultureInfo.InvariantCulture)));
        }
        finally { _one.Release(); }
    }

    /// <summary>The account, looked up together with all others that aren't known yet. Nothing when the limit doesn't allow that.</summary>
    private async Task<Account?> AccountAsync(string handle, CancellationToken ct)
    {
        var known = (await store.ReadAsync<Accounts>(Documents.XAccounts, ct))?.Value.ByHandle ?? new Dictionary<string, Account>();
        var now = clock.GetUtcNow();
        bool IsKnown(string h) => known.TryGetValue(h.ToLowerInvariant(), out var a) && (a.Id is not null || now - a.At < LookAgain);
        if (IsKnown(handle)) return known[handle.ToLowerInvariant()];

        var page = await _desk.GetAsync(ct);
        var wanted = page.Handles.Where(h => !IsKnown(h) && !Same(h, handle)).Prepend(handle).Take(AccountsAtOnce).ToList();
        if (page.Spent + wanted.Count * XDesk.AccountPrice > page.MonthlyLimit) return null;
        var found = (await GetAsync<Users>("users/by?usernames=" + string.Join(',', wanted), ct)).data ?? [];
        await _desk.RecordAsync("", found.Count, XDesk.AccountPrice, ct);

        var ids = found.Where(u => u is { id: not null, username: not null }).ToDictionary(u => u.username!.ToLowerInvariant(), u => u.id);
        var all = new Dictionary<string, Account>(known);
        foreach (var h in wanted.Select(w => w.ToLowerInvariant())) all[h] = new Account(ids.GetValueOrDefault(h), now);
        await store.UpdateAsync<Accounts>(Documents.XAccounts, _ => new Accounts(all), ct);
        return all[handle.ToLowerInvariant()];
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct) where T : class
    {
        try
        {
            return JsonAnswer.Read<T>((await web.FetchAsync(new SourceRequest(new Uri(Api + path)) { Token = token }, ct)).Body) ?? throw new FetchException("X’s answer could not be read.");
        }
        catch (FetchException e) when (e.Status is 401 or 402 or 429)
        {
            // The same for everyone, so nobody else is asked for in this run.
            throw _refused = new FetchException(e.Status switch
            {
                401 => "X refused the token. Set a new one as X:BearerToken.",
                402 => "X asks for more credit, or its spending limit is reached.",
                _ => "X asked for fewer requests.",
            }, e) { Status = e.Status, RetryAfter = e.RetryAfter };
        }
    }

    private static Post? PostOf(Tweet t, string handle)
    {
        if (t.id is null) return null;
        var text = (t.note_tweet?.text ?? t.text ?? "").Trim();
        var links = (t.note_tweet?.entities?.urls ?? []).Concat(t.entities?.urls ?? []).Where(u => u.url is not null).DistinctBy(u => u.url)
            .Select(u => (Short: u.url!, Address: PlainText.WebLink(u.unwound_url ?? u.expanded_url), Url: u)).ToList();
        var about = links.FirstOrDefault(l => l.Address is not null && !IsX(l.Address));
        // A quoted post or a picture has a link too, which says nothing. Neither does the link at the end.
        foreach (var l in links)
            text = text.Replace(l.Short, l.Address is null || IsX(l.Address) || text.EndsWith(l.Short, StringComparison.Ordinal) ? "" : l.Url.display_url ?? l.Address).Trim();
        return new Post(t.id, t.id, WebUtility.HtmlDecode(text), DateTimeOffset.TryParse(t.created_at, CultureInfo.InvariantCulture, out var at) ? at.ToUniversalTime() : null,
            $"https://x.com/{handle}/status/{t.id}")
        {
            Link = about.Address, LinkTitle = about.Url?.title, Image = PlainText.WebLink(about.Url?.images?.FirstOrDefault()?.url),
        };
    }

    private static bool IsX(string address) => new Uri(address).Host is var h && (h is "x.com" or "twitter.com" || h.EndsWith(".x.com", StringComparison.Ordinal) || h.EndsWith(".twitter.com", StringComparison.Ordinal));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed record Users(List<User>? data);
    private sealed record User(string? id, string? username);
    private sealed record Timeline(List<Tweet>? data, List<Problem>? errors);
    private sealed record Problem(string? title);
    private sealed record Tweet(string? id, string? text, string? created_at, Entities? entities, Note? note_tweet);
    private sealed record Note(string? text, Entities? entities);
    private sealed record Entities(List<Url>? urls);
    private sealed record Url(string? url, string? expanded_url, string? unwound_url, string? display_url, string? title, List<Picture>? images);
    private sealed record Picture(string? url);
}
