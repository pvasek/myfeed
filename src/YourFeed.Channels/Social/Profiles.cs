using System.Text.Json;
using YourFeed.Core;
using YourFeed.Core.Fetching;

namespace YourFeed.Channels.Social;

/// <param name="VerifiedLinks">Pages that link back, as the network has checked itself.</param>
public sealed record Profile(string Address, string Name, string Description, IReadOnlyList<string> VerifiedLinks);

/// <summary>Accounts on the networks the app reads.</summary>
public sealed class Profiles(IWebFetcher web)
{
    private const string Bluesky = "https://public.api.bsky.app/xrpc/";

    public async Task<Profile?> BlueskyAsync(string handle, CancellationToken ct = default) =>
        (await GetAsync<Actor>($"{Bluesky}app.bsky.actor.getProfile?actor={Uri.EscapeDataString(handle)}", ct))?.ToProfile();

    public async Task<IReadOnlyList<Profile>> SearchBlueskyAsync(string text, CancellationToken ct = default) =>
        [.. ((await GetAsync<Actors>($"{Bluesky}app.bsky.actor.searchActors?q={Uri.EscapeDataString(text)}&limit=5", ct))?.actors ?? []).Select(a => a.ToProfile()).OfType<Profile>()];

    public async Task<Profile?> MastodonAsync(string instance, string user, CancellationToken ct = default)
    {
        var account = await GetAsync<Account>($"https://{instance}/api/v1/accounts/lookup?acct={Uri.EscapeDataString(user)}", ct);
        if (account?.username is null) return null;
        return new Profile($"https://{instance}/@{account.username}", account.display_name is { Length: > 0 } n ? n : account.username, account.note ?? "",
            [.. (account.fields ?? []).Where(f => f.verified_at is not null).Select(f => f.value ?? "")]);
    }

    private async Task<T?> GetAsync<T>(string address, CancellationToken ct) where T : class
    {
        try { return JsonAnswer.Read<T>((await web.FetchAsync(new SourceRequest(new Uri(address)), ct)).Body); }
        catch (FetchException) { return null; }
    }

    private sealed record Actors(List<Actor>? actors);

    private sealed record Actor(string? handle, string? displayName, string? description)
    {
        public Profile? ToProfile() => handle is null ? null : new Profile("https://bsky.app/profile/" + handle, displayName is { Length: > 0 } n ? n : handle, description ?? "", []);
    }

    private sealed record Account(string? username, string? display_name, string? note, List<Field>? fields);

    private sealed record Field(string? value, string? verified_at);
}
