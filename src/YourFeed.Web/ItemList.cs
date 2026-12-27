using System.Globalization;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Core.Reading;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Web;

/// <summary>Everything collected in the last seven days, by day in the owner's time zone.</summary>
public sealed class ItemList(IDocumentStore store, TimeProvider clock, LocalTime local)
{
    public async Task<object> GetAsync(CancellationToken ct)
    {
        var today = local.DayOf(clock.GetUtcNow());
        var from = today.AddDays(-6);
        var channels = await ChannelDirectory.LoadAsync(store, ct);
        var items = await new ItemLog(store).ReadAsync(from.AddDays(-1), today.AddDays(1), ct);

        var leftOut = (await new VerdictLog(store).ReadAsync(from.AddDays(-1), today.AddDays(1), ct)).Where(v => !v.Keep).ToDictionary(v => v.Id, v => v.Reason);
        var listed = items.Where(i => local.DayOf(i.Published) >= from && i.Published <= clock.GetUtcNow().AddDays(1)).ToList();

        // One entry per page, under the time of its first appearance, with every source.
        var joined = Joining.Join([.. listed.Where(i => !leftOut.ContainsKey(i.Id))], LinkIndex.Empty, channels.PersonOf).Items;
        var state = (await store.ReadAsync<ReaderState>(Documents.ReaderState, ct))?.Value ?? new ReaderState();
        var placed = (await store.ReadAsync<PlacedItems>(Documents.Placed, ct))?.Value ?? PlacedItems.Empty;
        bool IsRead(Item item) => state.HasReadItem(item.Id, placed.Items.GetValueOrDefault(item.Id));
        string SourceOf(Item item) => channels.NameOf(item.ChannelId);

        return new
        {
            LeftOut = listed.Where(i => leftOut.ContainsKey(i.Id)).OrderByDescending(i => i.Published)
                .Select(i => new { i.Id, i.Title, i.Link, Source = channels.NameOf(i.ChannelId), Reason = leftOut[i.Id], IsRead = IsRead(i) }),
            Days = joined
                .OrderByDescending(j => j.Lead.Published)
                .GroupBy(j => local.DayOf(j.Lead.Published))
                .Select(day => new
                {
                    Date = day.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Items = day.Select(j => new
                    {
                        j.Lead.Id, j.Lead.Title, j.Lead.Link, j.Lead.Excerpt, j.Lead.Published,
                        Source = string.Join(", ", j.All.Select(SourceOf).Distinct()), IsRead = j.All.Any(IsRead),
                    }),
                }),
        };
    }
}
