using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Core;

/// <summary>How every channel answers from one place, to compare a laptop with Azure.</summary>
public sealed record ChannelReport(DateTimeOffset Made, IReadOnlyList<ChannelReport.Line> Channels)
{
    public sealed record Line(string ChannelId, string Title, string Address, bool Works, string Outcome);

    public static string Name(string place) => $"reports/{place}.json";

    public static async Task<ChannelReport> MakeAsync(
        IDocumentStore store, IEnumerable<Collecting.IChannelReader> readers, TimeProvider clock, CancellationToken ct)
    {
        var byKind = readers.ToDictionary(r => r.Kind);
        var channels = ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels;
        var lines = new System.Collections.Concurrent.ConcurrentBag<Line>();
        await Parallel.ForEachAsync(channels.Where(c => c.State == ChannelState.Active && byKind.ContainsKey(c.Kind)),
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (channel, token) =>
            {
                try
                {
                    var result = await byKind[channel.Kind].FetchAsync(channel, new Collecting.FetchCursor(), token);
                    lines.Add(new Line(channel.Id, channel.Title, channel.Address, true, $"{result.Entries.Count} entr{(result.Entries.Count == 1 ? "y" : "ies")}"));
                }
                catch (FetchException e)
                {
                    lines.Add(new Line(channel.Id, channel.Title, channel.Address, false, e.Message));
                }
            });
        return new ChannelReport(clock.GetUtcNow(), [.. lines.OrderBy(l => l.Title, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>Channels that work in one place and not in the other.</summary>
    public IReadOnlyList<(Line Here, Line There)> Differences(ChannelReport other)
    {
        var there = other.Channels.ToDictionary(c => c.ChannelId);
        return [.. Channels.Where(c => there.TryGetValue(c.ChannelId, out var t) && t.Works != c.Works).Select(c => (c, there[c.ChannelId]))];
    }
}
