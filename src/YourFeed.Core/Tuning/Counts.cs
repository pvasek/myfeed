using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Storage;

namespace YourFeed.Core.Tuning;

/// <summary>What a channel brought, and what of it was kept.</summary>
public sealed record SourceCount(int Received, int Kept)
{
    /// <summary>Mute for a source of which almost nothing is kept, Boost for one of which almost everything is.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Weight? Suggested => Received >= 10 && Kept * 10 <= Received ? Weight.Mute : Received >= 5 && Kept * 10 >= Received * 9 ? Weight.Boost : null;
}

public sealed record SourceCounts(DateTimeOffset At, IReadOnlyDictionary<string, SourceCount> Channels)
{
    public static readonly SourceCounts Empty = new(default, new Dictionary<string, SourceCount>());

    public SourceCount Of(string channelId) => Channels.GetValueOrDefault(channelId) ?? new SourceCount(0, 0);
}

/// <summary>Counts the last 60 days once a day, so that the page doesn't have to read the logs.</summary>
public sealed class CountStage(IDocumentStore store, TimeProvider clock)
{
    private const int Days = 60;

    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        if ((await store.ReadAsync<SourceCounts>(Documents.Counts, ct))?.Value is { } last && now - last.At < TimeSpan.FromHours(23)) return;

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var kept = (await new VerdictLog(store).ReadAsync(today.AddDays(-Days), today, ct)).Where(v => v.Keep).Select(v => v.Id).ToHashSet();
        var counts = (await new ItemLog(store).ReadAsync(today.AddDays(-Days), today, ct))
            .GroupBy(i => i.ChannelId).ToDictionary(c => c.Key, c => new SourceCount(c.Count(), c.Count(i => kept.Contains(i.Id))));
        await store.UpdateAsync<SourceCounts>(Documents.Counts, _ => new SourceCounts(now, counts), ct);
    }
}
