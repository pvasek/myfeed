using System.Text.RegularExpressions;
using YourFeed.Storage;

namespace YourFeed.Core.Sources;

/// <summary>People added by their X handle, what was found for them, and the owner's decisions.</summary>
public sealed partial class SuggestionDesk(IDocumentStore store, TimeProvider clock)
{
    private static readonly string[] NotHandles = ["i", "home", "explore", "search", "settings", "intent", "share", "hashtag", "messages", "notifications"];

    public static bool IsHandle(string text) => Handle().IsMatch(text) && !NotHandles.Contains(text.ToLowerInvariant());

    /// <summary>The handles in a text, each once, and the words that aren't any. Quotes around them come from spreadsheets.</summary>
    public static (IReadOnlyList<string> Handles, IReadOnlyList<string> Others) Read(string text)
    {
        var words = Separators().Split(text).Select(w => w.Trim('\'', '"', '‘', '’', '“', '”')).Where(w => w != "")
            .Select(w => ProfileLink().Match(w) is { Success: true } link ? link.Groups[1].Value : w.TrimStart('@')).ToLookup(IsHandle);
        return ([.. words[true].DistinctBy(Person.IdFor)], [.. words[false]]);
    }

    /// <summary>
    /// Adds a person for every handle in a text: plain, with an at sign, or as a link. Returns the new ones. Someone who was
    /// removed comes back with the places where they were read.
    /// </summary>
    public async Task<IReadOnlyList<Person>> AddHandlesAsync(string text, CancellationToken ct = default)
    {
        var people = Read(text).Handles.Select(h => new Person(Person.IdFor(h), h, h)).ToList();
        IReadOnlyList<Person> added = [];
        HashSet<string> back = [];
        await store.UpdateAsync<PeopleList>(Documents.People, current =>
        {
            current ??= PeopleList.Empty;
            back = [.. current.People.Where(k => k.IsRemoved && people.Any(p => p.Id == k.Id)).Select(k => k.Id)];
            added = [.. people.Where(p => back.Contains(p.Id) || current.People.All(k => k.Id != p.Id))];
            return added.Count == 0 ? current
                : new PeopleList([.. current.People.Select(k => back.Contains(k.Id) ? k with { IsRemoved = false } : k), .. added.Where(p => !back.Contains(p.Id))]);
        }, ct);
        if (back.Count > 0)
            await new SourcesDesk(store, clock).BringBackAsync([.. ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels
                .Where(c => c.State == ChannelState.Dormant && back.Contains(c.PersonId ?? "")).Select(c => c.Id)], ct);
        return added;
    }

    public async Task<IReadOnlyList<Suggestion>> WaitingAsync(CancellationToken ct = default) =>
        ((await store.ReadAsync<SuggestionList>(Documents.Suggestions, ct))?.Value ?? SuggestionList.Empty).Suggestions;

    /// <summary>
    /// Follows what is certainly theirs, and keeps the rest for the reader to decide. What no longer works is left out, and so is
    /// a copy of someone's posts on X when these are read on X itself.
    /// </summary>
    public async Task<(IReadOnlyList<Suggestion> Followed, IReadOnlyList<Suggestion> Waiting)> TakeAsync(IReadOnlyCollection<Suggestion> found, bool hasXToken, CancellationToken ct = default)
    {
        var onX = hasXToken ? ((await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings()).X.Handles.Select(Person.IdFor).ToHashSet() : [];
        var working = found.Where(s => Coverage.Works(s.Kind, s.LastPost, clock.GetUtcNow()) && !(s.IsMirror && onX.Contains(Person.IdFor(s.Handle)))).ToList();
        await AddAsync(working, ct);
        var certain = working.Where(s => s.IsStrong && !s.IsMirror).ToList();
        foreach (var s in certain) await ConfirmAsync(s.Id, ct);
        return (certain, [.. working.Except(certain)]);
    }

    public Task AddAsync(IReadOnlyCollection<Suggestion> found, CancellationToken ct = default) => found.Count == 0 ? Task.CompletedTask :
        ChangeAsync(s => [.. s.Where(k => found.All(f => f.Id != k.Id)), .. found], ct);

    /// <summary>The channel becomes the person's.</summary>
    public async Task<bool> ConfirmAsync(string id, CancellationToken ct = default)
    {
        if ((await WaitingAsync(ct)).FirstOrDefault(s => s.Id == id) is not { } suggestion) return false;
        if (suggestion.Replaces is { } moved)
        {
            await new SourcesDesk(store, clock).ReplaceAddressAsync(moved, suggestion.Address, ct);
            await ChangeAsync(s => [.. s.Where(k => k.Id != id)], ct);
            return true;
        }
        await AddHandlesAsync(suggestion.Handle, ct);
        await new SourcesDesk(store, clock).AddAsync(new NewChannel(suggestion.Kind, suggestion.Address, suggestion.Title)
        {
            PersonId = Person.IdFor(suggestion.Handle), IsMirror = suggestion.IsMirror,
        }, ct);
        await ChangeAsync(s => [.. s.Where(k => k.Id != id)], ct);
        return true;
    }

    /// <summary>It is someone else, and is never suggested again.</summary>
    public async Task<bool> RejectAsync(string id, CancellationToken ct = default)
    {
        if ((await WaitingAsync(ct)).FirstOrDefault(s => s.Id == id) is not { } suggestion) return false;
        var match = new Rejections.Match(suggestion.Handle, suggestion.Kind, suggestion.Address);
        await store.UpdateAsync<Rejections>(Documents.Rejections, r => new Rejections([.. (r ?? Rejections.Empty).Matches.Union([match])]), ct);
        await ChangeAsync(s => [.. s.Where(k => k.Id != id)], ct);
        return true;
    }

    public async Task<IReadOnlyList<string>> QueueAsync(CancellationToken ct = default) =>
        ((await store.ReadAsync<HandleQueue>(Documents.HandleQueue, ct))?.Value ?? HandleQueue.Empty).Handles;

    public Task EnqueueAsync(IReadOnlyCollection<string> handles, CancellationToken ct = default) =>
        store.UpdateAsync<HandleQueue>(Documents.HandleQueue, q =>
            new HandleQueue([.. (q ?? HandleQueue.Empty).Handles.Union(handles, StringComparer.OrdinalIgnoreCase)]), ct);

    public Task DequeueAsync(string handle, CancellationToken ct = default) =>
        store.UpdateAsync<HandleQueue>(Documents.HandleQueue, q => new HandleQueue([.. (q ?? HandleQueue.Empty).Handles.Where(h => h != handle)]), ct);

    private Task ChangeAsync(Func<IReadOnlyList<Suggestion>, IReadOnlyList<Suggestion>> change, CancellationToken ct) =>
        store.UpdateAsync<SuggestionList>(Documents.Suggestions, s => new SuggestionList(change((s ?? SuggestionList.Empty).Suggestions)), ct);

    [GeneratedRegex("^[A-Za-z0-9_]{1,15}$")]
    private static partial Regex Handle();

    [GeneratedRegex(@"[\s,;]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"^(?:https?://)?(?:www\.|mobile\.)?(?:x|twitter)\.com/@?([A-Za-z0-9_]{1,15})(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileLink();
}
