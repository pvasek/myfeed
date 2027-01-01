using MyFeed.Core.Collecting;
using MyFeed.Core.Editing;
using MyFeed.Core.Sources;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Core.Reading;

public sealed record FrontPage(
    IReadOnlyList<TileView> Tiles, IReadOnlyList<LeftOutView> LeftOut, DateTimeOffset? Newest, bool CanUndo, int Saved, IReadOnlyList<DayInMenu> Days);

/// <param name="IsUpdated">The reader has seen the story before, and it has gained something since.</param>
/// <param name="IsRead">The reader has opened the story as it is here.</param>
public sealed record TileView(Tile Tile, bool IsUpdated, bool IsRead);

/// <summary>A story in the list of the saved or of the read ones.</summary>
public sealed record ListedStory(Story Story, bool IsRead);

/// <param name="Next">Where the next part starts, when there is more.</param>
public sealed record ReadStories(IReadOnlyList<ListedStory> Stories, DateTimeOffset? Next);

public sealed record LeftOutView(LeftOutItem Item, bool IsKept, bool IsRead);

public sealed record DayInMenu(DateOnly Date, int Stories);

public sealed record DayPage(DateOnly Date, IReadOnlyList<TileView> Tiles, IReadOnlyList<DayItem> Items);

public sealed record DayItem(string Id, string Title, string? Link, string Outlet, DateTimeOffset Published, string? StoryId, bool IsRead);

public sealed record StoryPage(Story Story, IReadOnlyList<SourceView> Sources, bool IsSaved, int Feedback, Why Why);

/// <summary>Why a story is where it is: what the edition said, and the settings that apply to its sources.</summary>
public sealed record Why(string Reason, IReadOnlyList<string> Weights);

/// <param name="IsRead">The original was opened. On the page of the story itself, having read the story says nothing.</param>
public sealed record SourceView(StorySource Source, bool IsNew, bool IsRead);

/// <summary>What the reader sees, and what the reader does. Pages are put together from edition files and the reader's state.</summary>
public sealed class ReadingDesk(IDocumentStore store, TimeProvider clock, LocalTime local)
{
    private static readonly TimeSpan ShownAtMost = TimeSpan.FromDays(14);
    private static readonly TimeSpan ShownAtFirst = TimeSpan.FromDays(7);
    private static readonly TimeSpan RemembersReadFor = TimeSpan.FromDays(90);
    private const int ReadAtOnce = 24;
    private const int DaysInMenu = 7;
    private const int PlacesPerMention = 3;

    public async Task<FrontPage> FrontAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var state = (await StateAsync(ct)).At(now);
        var editions = await EditionsAsync(slot => slot > now - ShownAtMost, ct);
        var window = InWindow(editions, state, now);

        var days = Enumerable.Range(0, DaysInMenu).Select(back => local.DayOf(now).AddDays(-back)).Select(day => new DayInMenu(
            day, editions.Where(e => local.DayOf(e.Slot) == day).SelectMany(e => e.Tiles).Select(t => t.StoryId).Distinct().Count()));
        var mentions = (await store.ReadAsync<StoryMentions>(Documents.Mentions, ct))?.Value ?? StoryMentions.Empty;
        return new FrontPage(Merge(window, mentions, state),
            [.. LeftOutOf(window).Select(i => new LeftOutView(i, state.Kept.ContainsKey(i.ItemId), state.ReadItems.ContainsKey(i.ItemId)))],
            editions.Count == 0 ? null : editions[0].Slot, state.Undo is not null, state.Saved.Count, [.. days]);
    }

    /// <summary>What was left out at first can have become part of a story, or been left out for another reason, since.</summary>
    private static IEnumerable<LeftOutItem> LeftOutOf(IReadOnlyList<Edition> newestFirst)
    {
        var settled = new HashSet<string>();
        foreach (var edition in newestFirst)
        {
            settled.UnionWith(edition.Tiles.SelectMany(t => t.Items));
            foreach (var item in edition.LeftOut)
                if (settled.Add(item.ItemId)) yield return item;
        }
    }

    /// <summary>The stories that the front page would show now.</summary>
    public async Task<IReadOnlySet<string>> UnreadAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var state = (await StateAsync(ct)).At(now);
        var window = InWindow(await EditionsAsync(slot => slot > now - ShownAtMost, ct), state, now);
        return Merge(window, StoryMentions.Empty, state).Where(t => !t.IsRead).Select(t => t.Tile.StoryId).ToHashSet();
    }

    /// <summary>The front page is on screen, showing editions up to the given one.</summary>
    public async Task VisitAsync(DateTimeOffset? newest, CancellationToken ct = default)
    {
        var shown = await ExistingAsync(newest, ct);
        await ChangeAsync(s => s with { Shown = shown > s.Shown || s.Shown is null ? shown : s.Shown }, ct);
    }

    public async Task MarkReadAsync(DateTimeOffset newest, CancellationToken ct = default)
    {
        var slot = await ExistingAsync(newest, ct);
        await ChangeAsync(s => slot is null || s.Boundary >= slot ? s : s with { Boundary = slot, Undo = new ReaderState.BeforeMark(s.Boundary) }, ct);
    }

    public Task UndoAsync(CancellationToken ct = default) =>
        ChangeAsync(s => s.Undo is null ? s : s with { Boundary = s.Undo.Boundary, Undo = null }, ct);

    public async Task<DayPage> DayAsync(DateOnly day, CancellationToken ct = default)
    {
        var editions = await EditionsAsync(slot => local.DayOf(slot) == day, ct);
        var placed = (await store.ReadAsync<PlacedItems>(Documents.Placed, ct))?.Value ?? PlacedItems.Empty;
        var channels = await ChannelDirectory.LoadAsync(store, ct);
        var state = await StateAsync(ct);
        var items = (await new ItemLog(store).ReadAsync(day.AddDays(-1), day.AddDays(8), ct))
            .Where(i => local.DayOf(i.Published) == day).OrderByDescending(i => i.Published)
            .Select(i => (Item: i, Place: placed.Items.GetValueOrDefault(i.Id)))
            .Select(i => new DayItem(i.Item.Id, i.Item.Title, i.Item.Link, channels.NameOf(i.Item.ChannelId), i.Item.Published, i.Place?.StoryId, state.HasReadItem(i.Item.Id, i.Place)));
        return new DayPage(day, [.. Merge(editions, StoryMentions.Empty, state).Select(t => t with { IsUpdated = false })], [.. items]);
    }

    public async Task<StoryPage?> StoryAsync(string id, CancellationToken ct = default)
    {
        if (!IsId(id) || (await store.ReadAsync<Story>(Documents.Story(id), ct))?.Value is not { } story) return null;
        var now = clock.GetUtcNow();
        var state = (await StateAsync(ct)).At(now);
        var tiles = InWindow(await EditionsAsync(slot => slot > now - ShownAtMost, ct), state, now).SelectMany(e => e.Tiles).Where(t => t.StoryId == id).ToList();
        var added = tiles.Count > 0 && tiles.All(t => t.Updated) ? tiles.SelectMany(t => t.Items).ToHashSet() : [];
        return new StoryPage(story, [.. story.Sources.Select(s => new SourceView(s, added.Contains(s.ItemId), state.ReadItems.ContainsKey(s.ItemId)))], state.Saved.ContainsKey(id),
            state.Feedback.GetValueOrDefault(id), new Why(story.Reason, await WeightsOfAsync(story, ct)));
    }

    private async Task<IReadOnlyList<string>> WeightsOfAsync(Story story, CancellationToken ct)
    {
        var channels = await ChannelDirectory.LoadAsync(store, ct);
        var weights = await Weights.LoadAsync(store, channels, ct);
        return [.. story.Sources.Select(s => s.ChannelId).Distinct().Select(c => (Channel: c, Setting: weights.OfSource(c)))
            .Where(c => c.Setting is { Weight: not Weight.Normal })
            .Select(c => $"{channels.NameOf(c.Channel)}: {c.Setting!.Value.Weight}, set for {(c.Setting.Value.IsChannels ? "this source" : channels.PersonNameOf(c.Channel))}")];
    }

    /// <summary>1 for more like this, -1 for less, 0 to take it back. False when that makes no sense.</summary>
    public async Task<bool> FeedbackAsync(string id, int value, CancellationToken ct = default)
    {
        if (value is < -1 or > 1 || !await ExistsAsync(id, ct)) return false;
        await ChangeAsync(s =>
        {
            var feedback = new Dictionary<string, int>(s.Feedback);
            if (value == 0) feedback.Remove(id);
            else feedback[id] = value;
            return s with { Feedback = feedback };
        }, ct);
        await RecordAsync(value switch { 1 => "more", -1 => "less", _ => "neither" }, id, ct);
        return true;
    }

    public async Task OpenedAsync(string id, CancellationToken ct = default)
    {
        if (!IsId(id) || (await store.ReadAsync<Story>(Documents.Story(id), ct))?.Value is not { } story) return;
        var now = clock.GetUtcNow();
        await ChangeAsync(s => Opened(s, story, now), ct);
        await RecordAsync("open", id, ct);
    }

    /// <summary>The original of an item was opened. Gives the story that is read with it, because this was the last of its sources.</summary>
    public async Task<string?> OpenedItemAsync(string itemId, CancellationToken ct = default)
    {
        if (!IsId(itemId)) return null;
        var now = clock.GetUtcNow();
        var storyId = (await store.ReadAsync<PlacedItems>(Documents.Placed, ct))?.Value.Items.GetValueOrDefault(itemId)?.StoryId;
        var story = storyId is null ? null : (await store.ReadAsync<Story>(Documents.Story(storyId), ct))?.Value;
        var (isRead, wasRead) = (false, false);
        await ChangeAsync(s =>
        {
            wasRead = story is not null && s.HasRead(story.Id, story.Updated);
            s = s with { ReadItems = new Dictionary<string, DateTimeOffset>(s.ReadItems.Where(r => r.Value > now - RemembersReadFor)) { [itemId] = now } };
            isRead = story is not null && story.Sources.All(x => s.HasReadItem(x.ItemId, new PlacedItems.Place(story.Id, x.Added)));
            return isRead ? Opened(s, story!, now) : s;
        }, ct);
        if (isRead && !wasRead) await RecordAsync("open", story!.Id, ct);
        return isRead ? story!.Id : null;
    }

    private static ReaderState Opened(ReaderState s, Story story, DateTimeOffset now) => s with
    {
        Read = new Dictionary<string, ReaderState.Opening>(s.Read.Where(r => r.Value.At > now - RemembersReadFor)) { [story.Id] = new(story.Updated, now) },
    };

    /// <summary>False when there is no such story.</summary>
    public async Task<bool> SaveAsync(string id, CancellationToken ct = default)
    {
        if (!await ExistsAsync(id, ct)) return false;
        var now = clock.GetUtcNow();
        await ChangeAsync(s => s.Saved.ContainsKey(id) ? s : s with { Saved = new Dictionary<string, DateTimeOffset>(s.Saved) { [id] = now } }, ct);
        await RecordAsync("save", id, ct);
        return true;
    }

    public async Task UnsaveAsync(string id, CancellationToken ct = default)
    {
        await ChangeAsync(s => s with { Saved = s.Saved.Where(p => p.Key != id).ToDictionary() }, ct);
        await RecordAsync("unsave", id, ct);
    }

    public async Task<IReadOnlyList<ListedStory>> SavedAsync(CancellationToken ct = default)
    {
        var stories = new List<ListedStory>();
        var state = await StateAsync(ct);
        foreach (var (id, _) in state.Saved.OrderByDescending(s => s.Value))
            if ((await store.ReadAsync<Story>(Documents.Story(id), ct))?.Value is { } story) stories.Add(new ListedStory(story, state.HasRead(id, story.Updated)));
        return stories;
    }

    /// <summary>
    /// What was read, the last one first, a part at a time. A story that has gained something since is unread again, so it is not among them,
    /// and a part can be shorter for it.
    /// </summary>
    /// <param name="before">Where the part before this one ended.</param>
    public async Task<ReadStories> ReadStoriesAsync(DateTimeOffset? before = null, CancellationToken ct = default)
    {
        var state = await StateAsync(ct);
        var forgotten = clock.GetUtcNow() - RemembersReadFor;
        var rest = state.Read.Where(r => r.Value.At > forgotten && !(r.Value.At >= before)).OrderByDescending(r => r.Value.At).ToList();
        var part = rest.Take(ReadAtOnce).ToList();
        var stories = await Task.WhenAll(part.Select(async r => (await store.ReadAsync<Story>(Documents.Story(r.Key), ct))?.Value));
        return new ReadStories([.. stories.OfType<Story>().Where(s => state.HasRead(s.Id, s.Updated)).Select(s => new ListedStory(s, true))],
            rest.Count > part.Count ? part[^1].Value.At : null);
    }

    /// <summary>The item should not have been left out. It goes into the next edition.</summary>
    public async Task<bool> KeepAsync(string itemId, CancellationToken ct = default)
    {
        if (!IsId(itemId)) return false;
        var now = clock.GetUtcNow();
        await ChangeAsync(s => s.Kept.ContainsKey(itemId) ? s : s with { Kept = new Dictionary<string, DateTimeOffset>(s.Kept) { [itemId] = now } }, ct);
        await RecordAsync("keep", itemId, ct);
        return true;
    }

    private static IReadOnlyList<Edition> InWindow(IReadOnlyList<Edition> editions, ReaderState state, DateTimeOffset now) =>
        [.. editions.Where(e => e.Slot > (state.Boundary ?? now - ShownAtFirst))];

    /// <summary>
    /// Each story once, in its newest version. The first stories of every edition come before the second ones,
    /// so a busy day doesn't bury what mattered the day before. Each digest that points to a story moves it up.
    /// </summary>
    private static List<TileView> Merge(IReadOnlyList<Edition> newestFirst, StoryMentions mentions, ReaderState state)
    {
        int Mentions(Tile t) => mentions.Stories.GetValueOrDefault(t.StoryId);
        var all = newestFirst.SelectMany(e => e.Tiles.Select((tile, position) => (tile, position, e.Built))).ToList();
        var firstSeenHere = all.Where(t => !t.tile.Updated).Select(t => t.tile.StoryId).ToHashSet();
        return [.. all.DistinctBy(t => t.tile.StoryId)
            .OrderByDescending(t => t.tile.NeedsAction).ThenBy(t => Math.Max(0, t.position - PlacesPerMention * Mentions(t.tile))).ThenByDescending(t => Mentions(t.tile)) // keeps newer before older otherwise
            .Select(t => new TileView(t.tile, !firstSeenHere.Contains(t.tile.StoryId), state.HasRead(t.tile.StoryId, t.Built)))];
    }

    private async Task<IReadOnlyList<Edition>> EditionsAsync(Func<DateTimeOffset, bool> wanted, CancellationToken ct)
    {
        var editions = new List<Edition>();
        foreach (var name in (await store.ListAsync(Documents.EditionsFolder, ct)).Reverse())
            if (Documents.EditionSlot(name) is { } slot && wanted(slot) && (await store.ReadAsync<Edition>(name, ct))?.Value is { } edition) editions.Add(edition);
        return editions;
    }

    /// <summary>The newest edition there is, up to the given time. A page can't have shown more than that.</summary>
    private async Task<DateTimeOffset?> ExistingAsync(DateTimeOffset? newest, CancellationToken ct) =>
        (await store.ListAsync(Documents.EditionsFolder, ct)).Select(Documents.EditionSlot).Where(s => s <= newest).Max();

    private async Task<bool> ExistsAsync(string id, CancellationToken ct) => IsId(id) && await store.ReadAsync<Story>(Documents.Story(id), ct) is not null;

    private static bool IsId(string id) => id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private async Task<ReaderState> StateAsync(CancellationToken ct) => (await store.ReadAsync<ReaderState>(Documents.ReaderState, ct))?.Value ?? new ReaderState();

    private Task ChangeAsync(Func<ReaderState, ReaderState> change, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return store.UpdateAsync<ReaderState>(Documents.ReaderState, s => change((s ?? new ReaderState()).At(now)) with { LastActivity = now }, ct);
    }

    private Task RecordAsync(string kind, string subject, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return store.AppendAsync(Documents.Events(now), [new ReaderEvent(Guid.NewGuid().ToString("n"), now, kind, subject)], ct);
    }
}
