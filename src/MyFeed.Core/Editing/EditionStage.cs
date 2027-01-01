using MyFeed.Core.Asking;
using MyFeed.Core.Collecting;
using MyFeed.Core.Reading;
using MyFeed.Core.Sources;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Core.Editing;

/// <summary>Builds the day's edition once its time has passed and something is waiting. Once a day, so that everything about the same thing is seen, and paid for, together. The reader can also ask for one.</summary>
public sealed class EditionStage(IDocumentStore store, ClaudeSteps claude, TimeProvider clock, LocalTime local)
{
    private static readonly TimeSpan Running = TimeSpan.FromHours(72);
    private static readonly TimeSpan Remember = TimeSpan.FromDays(60);
    private static readonly TimeSpan HeldAtMost = TimeSpan.FromDays(7);
    private const int DaysBack = 14;
    private const int ShownAtMost = 150;

    /// <summary>This part of a page, a fifth, is open to new stories however much is unread.</summary>
    private const int AlwaysRoomFor = 5;

    public Task RunAsync(CancellationToken ct = default) => RunAsync(isAskedFor: false, ct);

    /// <summary>Builds an edition at once, also when the day's edition is out or not due yet. False when nothing is waiting.</summary>
    public Task<bool> BuildNowAsync(CancellationToken ct = default) => RunAsync(isAskedFor: true, ct);

    private async Task<bool> RunAsync(bool isAskedFor, CancellationToken ct)
    {
        var mentions = await DigestMentions.LoadAsync(store, clock.GetUtcNow(), ct);
        var isBuilt = await BuildAsync(mentions, isAskedFor, ct);
        await CountMentionsAsync(mentions, ct);
        return isBuilt;
    }

    /// <summary>A digest often comes after the story it points to, so the front page learns of it separately.</summary>
    private async Task CountMentionsAsync(DigestMentions mentions, CancellationToken ct)
    {
        var links = (await store.ReadAsync<LinkIndex>(Documents.Links, ct))?.Value ?? LinkIndex.Empty;
        var placed = (await store.ReadAsync<PlacedItems>(Documents.Placed, ct))?.Value ?? PlacedItems.Empty;
        var stories = new Dictionary<string, int>();
        foreach (var (link, count) in mentions.All)
            if (links.Links.TryGetValue(link, out var known) && placed.Items.GetValueOrDefault(known.ItemId)?.StoryId is { } story)
                stories[story] = Math.Max(stories.GetValueOrDefault(story), count);
        if (stories.Count == 0 && await store.ReadAsync<StoryMentions>(Documents.Mentions, ct) is null) return;
        await store.UpdateAsync<StoryMentions>(Documents.Mentions, _ => new StoryMentions(stories), ct);
    }

    private async Task<bool> BuildAsync(DigestMentions mentions, bool isAskedFor, CancellationToken ct)
    {
        // A run that died while writing is finished first.
        var isFinished = false;
        if ((await store.ReadAsync<EditionDraft>(Documents.Draft, ct))?.Value is { Applied: false } unfinished)
        {
            await ApplyAsync(unfinished, ct);
            isFinished = true;
        }

        var now = clock.GetUtcNow();
        var preferences = (await store.ReadAsync<Preferences>(Documents.Preferences, ct))?.Value ?? new Preferences();
        var editions = await store.ListAsync(Documents.EditionsFolder, ct);
        var slot = isAskedFor ? FreeSlot(now, editions) : LatestSlot(now, preferences.EditionHour);
        var name = Documents.Edition(slot);
        // Also a later one: after a change to an earlier hour, today's edition may be out already.
        if (!isAskedFor && editions.Any(e => Documents.EditionSlot(e) >= slot)) return isFinished;

        var placed = (await store.ReadAsync<PlacedItems>(Documents.Placed, ct))?.Value ?? PlacedItems.Empty;
        var links = (await store.ReadAsync<LinkIndex>(Documents.Links, ct))?.Value ?? LinkIndex.Empty;
        var channels = await ChannelDirectory.LoadAsync(store, ct);

        var wanted = ((await store.ReadAsync<ReaderState>(Documents.ReaderState, ct))?.Value ?? new ReaderState()).Kept;

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var verdicts = (await new VerdictLog(store).ReadAsync(today.AddDays(-DaysBack), today, ct)).ToDictionary(v => v.Id);
        var waiting = (await new ItemLog(store).ReadAsync(today.AddDays(-DaysBack), today, ct))
            .Where(i => verdicts.ContainsKey(i.Id) && IsWaiting(i.Id)).ToList();
        // What the reader kept comes back even though it was left out before.
        bool IsWaiting(string id) => !placed.Items.TryGetValue(id, out var place) || (place.StoryId is null && (wanted.ContainsKey(id) || (place.Held && place.At > now - HeldAtMost)));
        bool IsKept(string id) => verdicts[id].Keep || wanted.ContainsKey(id);
        var weights = await Weights.LoadAsync(store, channels, ct);
        bool IsMuted(Item i) => !wanted.ContainsKey(i.Id) && weights.Of(i.ChannelId, verdicts[i.Id]) == Weight.Mute;
        var kept = waiting.Where(i => IsKept(i.Id) && !IsMuted(i)).ToList();
        if (kept.Count == 0) return isFinished;

        var (joined, index) = Joining.Join(kept, links, channels.PersonOf);
        var candidates = new List<Candidate>();
        var repeats = new Dictionary<string, PlacedItems.Place>();
        foreach (var j in joined)
        {
            var outlets = j.All.Select(i => channels.NameOf(i.ChannelId)).Distinct().ToList();
            var earlier = j.EarlierItem is not null ? placed.Items.GetValueOrDefault(j.EarlierItem)?.StoryId : null;
            var story = earlier is null ? null : (await store.ReadAsync<Story>(Documents.Story(earlier), ct))?.Value;
            // The same article from another feed is no news.
            if (story is not null && j.All.All(i => story.Sources.Any(s => KeyOf(s) == KeyOf(i))))
            {
                foreach (var item in j.All) repeats[item.Id] = new PlacedItems.Place(story.Id, now) { Since = story.Updated };
                continue;
            }
            candidates.Add(new Candidate(j, [.. j.All.Select(i => verdicts[i.Id])], outlets)
            {
                Coverage = j.All.DistinctBy(KeyOf).Select(i => channels.PersonOf(i.ChannelId)).Distinct().Count(), Digests = mentions.Of(j.All),
                IsBoosted = j.All.Any(i => weights.Of(i.ChannelId, verdicts[i.Id]) == Weight.Boost),
                BelongsTo = story,
            });
        }

        if (candidates.Count == 0)
        {
            await store.UpdateAsync<PlacedItems>(Documents.Placed, p => new PlacedItems((p ?? PlacedItems.Empty).Items.Concat(repeats).DistinctBy(x => x.Key).ToDictionary()), ct);
            return isFinished;
        }

        var groups = await GroupAsync(candidates, await RunningAsync(now, ct), preferences.HowMuch, ct);
        bool IsExempt(Item i) => verdicts[i.Id].NeedsAction || wanted.ContainsKey(i.Id);
        var over = new List<LeftOutItem>();
        var held = new List<LeftOutItem>();
        groups = WorthReading(groups, channels, wanted.ContainsKey, over);
        groups = LimitPeople(groups, preferences.PerPerson, await TodayByPersonAsync(placed, channels, now, ct), channels, IsExempt, over);
        groups = LimitTiles(groups, preferences.Ceiling, await new ReadingDesk(store, clock, local).UnreadAsync(ct), channels, IsExempt, over, held);
        var stories = new List<Story>();
        foreach (var group in groups) stories.Add(await StoryOfAsync(group, channels, now, ct));

        var edition = new Edition(slot, now, [.. groups.Zip(stories, TileOf)],
            [.. waiting.Where(i => !IsKept(i.Id)).Select(i => LeftOut(i, verdicts[i.Id].Reason, verdicts[i.Id].Category)),
             .. waiting.Where(i => IsKept(i.Id) && IsMuted(i)).Select(i => LeftOut(i, "Muted", "muted")), .. over,
             .. held.Where(i => !placed.Items.ContainsKey(i.ItemId))]); // said once, however long it waits
        LeftOutItem LeftOut(Item i, string reason, string category) => new(i.Id, i.Title, i.Link, channels.NameOf(i.ChannelId), reason, category);

        var places = placed.Items.Where(p => p.Value.At > now - Remember).ToDictionary();
        foreach (var (item, place) in repeats) places[item] = place;
        foreach (var (group, story) in groups.Zip(stories))
            foreach (var item in group.Candidates.SelectMany(c => c.Joined.All)) places[item.Id] = new PlacedItems.Place(story.Id, now);
        foreach (var item in edition.LeftOut) places[item.ItemId] = new PlacedItems.Place(null, now);
        foreach (var item in held) places[item.ItemId] = new PlacedItems.Place(null, placed.Items.GetValueOrDefault(item.ItemId)?.At ?? now) { Held = true };

        // Kept whole before anything else is written, so that a crash never leads to asking again.
        var draft = new EditionDraft(name, edition, stories, new PlacedItems(places), index, false);
        await store.UpdateAsync<EditionDraft>(Documents.Draft, _ => draft, ct);
        await ApplyAsync(draft, ct);
        // Without stories it is stored all the same: it says what was left out, and the day isn't paid for again.
        return isFinished || stories.Count > 0;
    }

    /// <summary>How many items of each person the reader has been given today.</summary>
    private async Task<Dictionary<string, int>> TodayByPersonAsync(PlacedItems placed, ChannelDirectory channels, DateTimeOffset now, CancellationToken ct)
    {
        var today = placed.Items.Where(p => p.Value.StoryId is not null && local.DayOf(p.Value.At) == local.DayOf(now)).Select(p => p.Key).ToHashSet();
        if (today.Count == 0) return [];
        var day = DateOnly.FromDateTime(now.UtcDateTime);
        return (await new ItemLog(store).ReadAsync(day.AddDays(-DaysBack), day, ct)).Where(i => today.Contains(i.Id))
            .GroupBy(i => channels.PersonOf(i.ChannelId)).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>Keeps a person's highest-ranked items. A story that others carry too stays, without the item that is too many.</summary>
    private static IReadOnlyList<Group> LimitPeople(
        IReadOnlyList<Group> groups, int limit, Dictionary<string, int> counts, ChannelDirectory channels, Func<Item, bool> isExempt, List<LeftOutItem> over)
    {
        var result = new List<Group>();
        foreach (var group in groups)
        {
            var candidates = new List<Candidate>();
            foreach (var candidate in group.Candidates)
            {
                var stay = new List<Item>();
                foreach (var item in candidate.Joined.All)
                {
                    var person = channels.PersonOf(item.ChannelId);
                    if (person != item.ChannelId && !isExempt(item) && counts.GetValueOrDefault(person) >= limit)
                    {
                        over.Add(new LeftOutItem(item.Id, item.Title, item.Link, channels.NameOf(item.ChannelId), "Over the limit for " + channels.PersonNameOf(item.ChannelId), "limit"));
                        continue;
                    }
                    counts[person] = counts.GetValueOrDefault(person) + 1;
                    stay.Add(item);
                }
                if (stay.Count > 0) candidates.Add(candidate with { Joined = candidate.Joined with { Lead = stay[0], Others = [.. stay.Skip(1)] } });
            }
            if (candidates.Count > 0) result.Add(group with { Candidates = candidates });
        }
        return result;
    }

    /// <summary>Drops what isn't worth the reader's time: updates that add nothing, and stories of little interest. A day can end up with none.</summary>
    private static IReadOnlyList<Group> WorthReading(IReadOnlyList<Group> groups, ChannelDirectory channels, Func<string, bool> isWanted, List<LeftOutItem> over)
    {
        var result = new List<Group>();
        foreach (var group in groups)
        {
            // What the story already warns of is no reason to bring it back.
            var isExempt = (group.Candidates.Any(c => c.NeedsAction) && group.Existing?.NeedsAction != true)
                || group.Candidates.SelectMany(c => c.Joined.All).Any(i => isWanted(i.Id));
            if (!isExempt && group is { Existing: not null, AddsNews: false })
                over.AddRange(ItemsOf(group, channels, $"Adds nothing new to “{group.Existing.Title}”", "repeat"));
            else if (!isExempt && group is { Existing: null, Interest: Interest.Low })
                over.AddRange(ItemsOf(group, channels, group.Reason == "" ? "Not interesting enough" : group.Reason, "interest"));
            else result.Add(group);
        }
        return result;
    }

    private static IEnumerable<LeftOutItem> ItemsOf(Group group, ChannelDirectory channels, string reason, string category) =>
        group.Candidates.SelectMany(c => c.Joined.All).Select(i => new LeftOutItem(i.Id, i.Title, i.Link, channels.NameOf(i.ChannelId), reason, category));

    /// <summary>
    /// Keeps the highest-ranked new stories. What needs action, was kept by hand or continues a story always stays.
    /// The more is unread, the fewer are added, and once a whole page is unread only the most interesting. What would have
    /// fitted otherwise is held, and tried again in the next editions.
    /// </summary>
    private static IReadOnlyList<Group> LimitTiles(
        IReadOnlyList<Group> groups, int ceiling, IReadOnlySet<string> unread, ChannelDirectory channels, Func<Item, bool> isExempt, List<LeftOutItem> over, List<LeftOutItem> held)
    {
        bool Stays(Group g) => g.Existing is not null || g.Candidates.SelectMany(c => c.Joined.All).Any(isExempt);
        var full = ceiling - groups.Count(Stays);
        // An unread story that is continued is on the page once.
        var behind = unread.Except(groups.Select(g => g.Existing?.Id)).Count();
        var room = Math.Min(full, Math.Max(ceiling / AlwaysRoomFor, full - behind));
        var result = new List<Group>();
        foreach (var group in groups)
        {
            if (Stays(group))
            {
                result.Add(group);
                continue;
            }
            var fitsOtherwise = full-- > 0;
            if (room > 0 && (behind < ceiling || group.Interest == Interest.High))
            {
                room--;
                result.Add(group);
            }
            else if (fitsOtherwise) held.AddRange(ItemsOf(group, channels, "Waits for up to a week, until you have read more", "held"));
            else over.AddRange(ItemsOf(group, channels, "Beyond the length you chose for the page", "limit"));
        }
        return result;
    }

    /// <summary>Every candidate ends up in exactly one group, whatever Claude answers.</summary>
    private async Task<IReadOnlyList<Group>> GroupAsync(IReadOnlyList<Candidate> candidates, IReadOnlyList<Story> running, HowMuch much, CancellationToken ct)
    {
        var byRule = candidates
            .OrderByDescending(c => c.Coverage + c.Digests)
            .ThenByDescending(c => c.IsBoosted).ThenByDescending(c => c.Joined.Lead.Published).ToList();
        // Also older stories, when an entry certainly belongs to them, so that Claude can say whether it adds anything.
        running = [.. running.Concat(byRule.Select(c => c.BelongsTo).OfType<Story>()).DistinctBy(s => s.Id)];
        var groups = await AskAsync([.. byRule.Take(ShownAtMost)], running, much, ct);
        // Without an answer nobody has judged them, so the order by rule decides alone.
        var unjudged = groups.Count == 0 ? Interest.High : Interest.Medium;

        // What certainly belongs to a story goes there.
        groups = [.. groups
            .Select(g => g with { Candidates = [.. g.Candidates.Where(c => c.BelongsTo is null || c.BelongsTo.Id == g.Existing?.Id)] })
            .Where(g => g.Candidates.Count > 0)];
        var missing = byRule.Except(groups.SelectMany(g => g.Candidates)).ToList();
        foreach (var candidate in missing.Where(c => c.BelongsTo is not null))
        {
            var story = candidate.BelongsTo!;
            var same = groups.FindIndex(g => g.Existing?.Id == story.Id);
            if (same >= 0) groups[same] = groups[same] with { Candidates = [.. groups[same].Candidates, candidate] };
            // It is about a page the story already has, and nobody said that it adds anything.
            else groups.Add(new Group(story, [candidate], story.Title, story.Subtitle, story.Topic, story.Developing, story.Reason) { AddsNews = false });
        }

        groups.AddRange(missing.Where(c => c.BelongsTo is null).Select(c =>
            new Group(null, [c], c.Joined.Lead.Title, PlainText.Shorten(c.Joined.Lead.Excerpt, 160), "", false, "") { Interest = unjudged }));
        return [.. groups.OrderByDescending(g => g.Candidates.Any(c => c.NeedsAction))]; // keeps the order otherwise
    }

    private async Task<List<Group>> AskAsync(IReadOnlyList<Candidate> candidates, IReadOnlyList<Story> running, HowMuch much, CancellationToken ct)
    {
        var learned = (await new LearnedDesk(store).SentencesAsync(ct)).Select(s => s.Text).ToList();
        for (var attempt = 1; ; attempt++)
        {
            try { return [.. await new Grouping(claude).AskAsync(candidates, running, learned, much, ct)]; }
            catch (ClaudeFailedException e) when (attempt == 1 && e is not ClaudeLimitException) { }
            catch (ClaudeFailedException) { return []; }
        }
    }

    private async Task<IReadOnlyList<Story>> RunningAsync(DateTimeOffset now, CancellationToken ct)
    {
        var ids = new List<string>();
        foreach (var name in await store.ListAsync(Documents.EditionsFolder, ct))
        {
            if (Documents.EditionSlot(name) < now - Running) continue;
            ids.AddRange((await store.ReadAsync<Edition>(name, ct))!.Value.Tiles.Select(t => t.StoryId));
        }
        var stories = new List<Story>();
        foreach (var id in ids.Distinct())
            if (await store.ReadAsync<Story>(Documents.Story(id), ct) is { } story) stories.Add(story.Value);
        return stories;
    }

    private async Task<Story> StoryOfAsync(Group group, ChannelDirectory channels, DateTimeOffset now, CancellationToken ct)
    {
        var known = group.Existing?.Sources ?? [];
        var items = group.Candidates.SelectMany(c => c.Joined.All).DistinctBy(KeyOf)
            .Where(i => known.All(s => s.ItemId != i.Id && KeyOf(s) != KeyOf(i)));
        var added = items.Select(i => new StorySource(
            i.Id, i.ChannelId, channels.NameOf(i.ChannelId), i.Title, i.IsPost ? i.PostLink ?? i.Link : i.Link, i.Excerpt, i.Published, now, i.IsPost)).ToList();

        var image = group.Existing?.Image;
        foreach (var source in added) image ??= (await store.ReadAsync<Article>(Documents.Article(source.ItemId), ct))?.Value.Image;

        return new Story(group.Existing?.Id ?? Hash.Of("story", group.Candidates[0].Joined.Lead.Id),
            group.Title, group.Subtitle, group.Topic, group.Developing, [.. known, .. added])
        {
            NeedsAction = group.Existing?.NeedsAction == true || group.Candidates.Any(c => c.NeedsAction),
            Image = image, Summary = group.Existing?.Summary, Reason = group.Reason, FirstSeen = group.Existing?.FirstSeen ?? now, Updated = now,
        };
    }

    private static string KeyOf(Item i) => Joining.ArticleKey(i.Id, i.Title, i.Link, i.IsPost);

    private static string KeyOf(StorySource s) => Joining.ArticleKey(s.ItemId, s.Title, s.Link, s.IsPost);

    private static Tile TileOf(Group group, Story story) => new(story.Id, story.Title, story.Subtitle, story.Topic, story.Sources.Count, story.Developing, story.NeedsAction)
    {
        Items = [.. group.Candidates.SelectMany(c => c.Joined.All).Select(i => i.Id)],
        Outlets = [.. story.Sources.Select(s => s.Outlet).Distinct()],
        Image = story.Image, Reason = story.Reason, Updated = group.Existing is not null,
        Link = story.Sources.Count == 1 ? story.Sources[0].Link : null,
        Newest = story.Sources.Max(s => s.Published),
    };

    private async Task ApplyAsync(EditionDraft draft, CancellationToken ct)
    {
        foreach (var story in draft.Stories) await store.UpdateAsync<Story>(Documents.Story(story.Id), _ => story, ct);
        await store.TryCreateAsync(draft.Name, draft.Edition, ct);
        await store.UpdateAsync<PlacedItems>(Documents.Placed, _ => draft.Placed, ct);
        await store.UpdateAsync<LinkIndex>(Documents.Links, _ => draft.Links, ct);
        await store.UpdateAsync<EditionDraft>(Documents.Draft, _ => draft with { Applied = true }, ct);
    }

    /// <summary>This minute, or the next one without an edition, because a name is used only once.</summary>
    private static DateTimeOffset FreeSlot(DateTimeOffset now, IReadOnlyList<string> editions)
    {
        var slot = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
        while (editions.Contains(Documents.Edition(slot))) slot = slot.AddMinutes(1);
        return slot;
    }

    private DateTimeOffset LatestSlot(DateTimeOffset now, int hour)
    {
        var today = local.DayOf(now);
        return new[] { today.AddDays(-1), today }.Select(day => local.At(day, new TimeOnly(hour, 0))).Where(s => s <= now).Max();
    }
}
