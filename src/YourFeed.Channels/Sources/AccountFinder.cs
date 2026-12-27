using System.Text.RegularExpressions;
using YourFeed.Channels.Social;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Channels.Sources;

/// <summary>Finds the account behind what a person typed.</summary>
public sealed partial class AccountFinder(IWebFetcher web, IDocumentStore store)
{
    private const int Shown = 5;

    /// <summary>The network of an account that was typed, or nothing when it is no account. A link like example.com/@name can also be something else, so its network is asked.</summary>
    public async Task<ChannelKind?> NetworkOfAsync(string typed, CancellationToken ct = default)
    {
        var text = typed.Trim();
        if (OnlyBluesky().IsMatch(text)) return ChannelKind.Bluesky;
        if (MastodonAddress().IsMatch(text)) return ChannelKind.Mastodon;
        return MastodonLink().Match(text) is { Success: true } l && await new Profiles(web).MastodonAsync(l.Groups[1].Value, l.Groups[2].Value, ct) is not null ? ChannelKind.Mastodon : null;
    }

    /// <exception cref="FetchException">When there is no such account, with the reason.</exception>
    public async Task<FoundFeed> PreviewAsync(ChannelKind kind, string typed, CancellationToken ct = default)
    {
        var text = typed.Trim();
        var profiles = new Profiles(web);
        Profile? profile;
        if (kind == ChannelKind.Bluesky)
        {
            var m = BlueskyAccount().Match(text);
            if (!m.Success) throw new FetchException("That is not a Bluesky account. Give a handle such as name.bsky.social, or a link to the profile.");
            profile = await profiles.BlueskyAsync(m.Groups[1].Value, ct);
        }
        else
        {
            var m = MastodonAddress().Match(text);
            var l = MastodonLink().Match(text);
            if (!m.Success && !l.Success) throw new FetchException("That is not a Mastodon account. Give an address such as @name@mastodon.social, or a link to the profile.");
            profile = m.Success ? await profiles.MastodonAsync(m.Groups[2].Value, m.Groups[1].Value, ct) : await profiles.MastodonAsync(l.Groups[1].Value, l.Groups[2].Value, ct);
            // Where accounts can't be looked up, the account's feed tells whether it exists.
            profile ??= m.Success ? new Profile($"https://{m.Groups[2].Value}/@{m.Groups[1].Value}", m.Groups[1].Value, "", []) : new Profile($"https://{l.Groups[1].Value}/@{l.Groups[2].Value}", l.Groups[2].Value, "", []);
        }
        if (profile is null) throw new FetchException("There is no such account.");

        var latest = await ReadAsync(kind, profile.Address, ct);
        var id = Channel.IdFor(kind, profile.Address);
        var channels = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels;
        return new FoundFeed(profile.Address, $"{profile.Name} · {kind}", [.. latest.Take(Shown)], channels.Any(c => c.Id == id && c.State == ChannelState.Active));
    }

    public async Task<IReadOnlyList<Entry>> ReadAsync(ChannelKind kind, string address, CancellationToken ct = default)
    {
        IChannelReader reader = kind == ChannelKind.Bluesky ? new BlueskyReader(web) : new MastodonReader(web);
        return (await reader.FetchAsync(new Channel("", kind, address, ""), new FetchCursor(), ct)).Entries;
    }

    [GeneratedRegex(@"^(?:(?:https?://)?bsky\.app/profile/|@)?((?!https?:)[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)/?$")]
    private static partial Regex BlueskyAccount();

    /// <summary>Handles on Bluesky are domains, so one without its usual ending needs an at sign to be told from a site.</summary>
    [GeneratedRegex(@"^(?:(?:https?://)?bsky\.app/profile/\S+|@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+|[A-Za-z0-9-]+\.bsky\.social)$", RegexOptions.IgnoreCase)]
    private static partial Regex OnlyBluesky();

    [GeneratedRegex(@"^@?([A-Za-z0-9_.-]+)@([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)$")]
    private static partial Regex MastodonAddress();

    [GeneratedRegex(@"^(?:https?://)?([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)/@([A-Za-z0-9_.-]+)/?$")]
    private static partial Regex MastodonLink();
}
