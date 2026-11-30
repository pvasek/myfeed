using System.Collections.Concurrent;
using YourFeed.Core.Editing;
using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Core.Collecting;

/// <summary>One collection over all channels.</summary>
public sealed class CollectionRun(IDocumentStore store, IEnumerable<IChannelReader> readers, TimeProvider clock, IReadOnlyList<Channel>? more = null)
{
    private static readonly TimeSpan FirstFetchWindow = TimeSpan.FromDays(7);
    private static readonly TimeSpan NewAtMost = TimeSpan.FromDays(30);
    private static readonly TimeSpan Remember = TimeSpan.FromDays(90);
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(7);
    private static readonly TimeSpan BackOff = TimeSpan.FromHours(23);
    private static readonly TimeSpan EarlyBy = TimeSpan.FromHours(1); // so a run at the same time isn't just too early
    private const int NewOnSiteAtMost = 10;
    private const int FailuresBeforeBackingOff = 5;
    private const int Parallel = 8;

    private readonly Dictionary<ChannelKind, IChannelReader> _readers = readers.ToDictionary(r => r.Kind);
    private readonly ItemLog _items = new(store);

    public async Task<RunSummary> RunAsync(CancellationToken ct = default)
    {
        var channels = (await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value.Channels ?? [];
        channels = [.. channels, .. more ?? []];
        var before = (await store.ReadAsync<HealthList>(Documents.Health, ct))?.Value ?? HealthList.Empty;
        var after = new ConcurrentDictionary<string, ChannelHealth>();
        var added = 0;

        var due = channels.Where(c => c.State == ChannelState.Active && _readers.ContainsKey(c.Kind) && !(before.Of(c.Id).NotBefore > clock.GetUtcNow()));
        await System.Threading.Tasks.Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = ct }, async (channel, token) =>
        {
            var (items, health) = await CollectAsync(channel, before.Of(channel.Id), token);
            after[channel.Id] = health;
            Interlocked.Add(ref added, items);
        });

        // Last, so that after a crash the next run fetches everything again.
        await store.UpdateAsync<HealthList>(Documents.Health, current =>
        {
            var all = new Dictionary<string, ChannelHealth>(current?.Channels ?? HealthList.Empty.Channels);
            foreach (var (id, health) in after) all[id] = health;
            return new HealthList(all);
        }, ct);
        return await store.UpdateAsync<RunSummary>(Documents.LastRun, _ =>
            new RunSummary(clock.GetUtcNow(), added, after.Count, after.Values.Count(h => h.Failures > 0)), ct);
    }

    private async Task<(int Items, ChannelHealth Health)> CollectAsync(Channel channel, ChannelHealth health, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        FetchResult result;
        try
        {
            result = await _readers[channel.Kind].FetchAsync(channel, new FetchCursor(health.ETag, health.LastModified), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return (0, Failed(health, e, now));
        }

        // Only reading is forgiven. A failure to store ends the run.
        var items = result.Unchanged ? 0 : await StoreAsync(channel, result.Entries, now, ct);
        var newest = result.Entries.Select(e => e.Published).Where(p => p <= now).Append(health.NewestEntry).Max();
        return (items, health with
        {
            ETag = result.Next.ETag, LastModified = result.Next.LastModified, NotBefore = _readers[channel.Kind].Interval is { } interval ? now + interval - EarlyBy : null,
            LastAttempt = now, LastSuccess = now, LastNewItem = items > 0 ? now : health.LastNewItem, NewestEntry = newest,
            UsualDays = UsualDays(result.Entries) ?? health.UsualDays, MovedTo = result.Unchanged ? health.MovedTo : result.MovedTo?.AbsoluteUri,
            Failures = 0, LastError = null,
        });
    }

    /// <summary>The middle of all gaps between entries, so that a pause doesn't count for much.</summary>
    private static int? UsualDays(IReadOnlyList<Entry> entries)
    {
        var dates = entries.Select(e => e.Published).OfType<DateTimeOffset>().OrderDescending().ToList();
        if (dates.Count < 3) return null;
        var gaps = dates.Zip(dates.Skip(1), (later, earlier) => (later - earlier).TotalDays).Order().ToList();
        return Math.Max(1, (int)Math.Round(gaps[gaps.Count / 2]));
    }

    private static ChannelHealth Failed(ChannelHealth health, Exception e, DateTimeOffset now)
    {
        var failures = health.Failures + 1;
        var asked = (e as FetchException)?.RetryAfter;
        var wait = asked > LongestWait ? LongestWait : asked;
        // Slightly under a day, so a run at the same time tomorrow isn't just too early.
        if (failures >= FailuresBeforeBackingOff && !(wait > BackOff)) wait = BackOff;
        return health with
        {
            LastAttempt = now, Failures = failures, NotBefore = now + wait,
            LastError = e is FetchException ? e.Message : $"Reading the channel failed unexpectedly ({e.GetType().Name}).",
        };
    }

    private async Task<int> StoreAsync(Channel channel, IReadOnlyList<Entry> entries, DateTimeOffset now, CancellationToken ct)
    {
        var seen = await store.ReadAsync<SeenList>(Documents.Seen(channel.Id), ct);
        var isFirst = seen is null;
        var listed = entries.DistinctBy(e => e.SourceId).ToList();

        bool IsNew(Entry e) =>
            isFirst ? e.Published > now - FirstFetchWindow
            : !seen!.Value.LastListed.ContainsKey(e.SourceId) && (e.Published is null || e.Published > now - NewAtMost);

        var items = listed.Where(IsNew).Select(e => new Item(
            Hash.Of(channel.Id, e.SourceId), channel.Id, e.Title, e.Link, e.Excerpt,
            e.Published is { } published && published <= now ? published : now, now) { Image = e.Image, IsPost = e.IsPost, PostLink = e.PostLink }).ToList();

        // A site that suddenly lists many unknown links has changed its layout rather than written that much.
        if (channel.Kind == ChannelKind.Site && items.Count > NewOnSiteAtMost) items = [];
        foreach (var e in listed.Where(e => channel.IsDigest && e.Html is not null && IsNew(e)))
            await store.TryCreateAsync(Documents.Digest(now, Hash.Of(channel.Id, e.SourceId)), DigestIssue.Read(e.Html!, new Uri(e.Link ?? channel.Address)), ct);
        foreach (var e in listed.Where(e => e.FullText is not null && IsNew(e)))
            await store.TryCreateAsync(Documents.FeedText(Hash.Of(channel.Id, e.SourceId)), new FeedText(e.FullText!), ct);

        // Items first: a crash in between repeats them, and readers drop repeats.
        await _items.AppendAsync(items, now, ct);
        await store.UpdateAsync<SeenList>(Documents.Seen(channel.Id), current =>
        {
            var last = (current?.LastListed ?? new Dictionary<string, DateTimeOffset>())
                .Where(s => s.Value > now - Remember).ToDictionary();
            foreach (var e in listed) last[e.SourceId] = now;
            return new SeenList(last);
        }, ct);
        return items.Count;
    }
}
