using YourFeed.Storage;

namespace YourFeed.Core.Collecting;

/// <summary>Collected items, one log per day of collection (UTC).</summary>
public sealed class ItemLog(IDocumentStore store)
{
    public Task AppendAsync(IReadOnlyCollection<Item> items, DateTimeOffset now, CancellationToken ct = default) =>
        items.Count == 0 ? Task.CompletedTask : store.AppendAsync(Documents.Items(DateOnly.FromDateTime(now.UtcDateTime)), items, ct);

    /// <summary>Items collected on the given days, inclusive, without repeats.</summary>
    public async Task<IReadOnlyList<Item>> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var byId = new OrderedDictionary<string, Item>();
        foreach (var name in await store.ListAsync(Documents.ItemsFolder, ct))
        {
            if (Documents.ItemsDay(name) is not { } day || day < from || day > to) continue;
            foreach (var item in await store.ReadLogAsync<Item>(name, ct)) byId.TryAdd(item.Id, item);
        }
        return [.. byId.Values];
    }
}
