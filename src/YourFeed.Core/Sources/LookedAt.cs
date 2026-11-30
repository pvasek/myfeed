using YourFeed.Storage;

namespace YourFeed.Core.Sources;

/// <summary>When something was last looked into, so that it is looked into once a month and the work is spread.</summary>
public sealed record LookedAt(IReadOnlyDictionary<string, DateTimeOffset> At)
{
    private static readonly TimeSpan Every = TimeSpan.FromDays(30);
    public static readonly LookedAt Empty = new(new Dictionary<string, DateTimeOffset>());

    public IEnumerable<T> Due<T>(IEnumerable<T> all, Func<T, string> idOf, DateTimeOffset now) =>
        all.Where(x => !At.TryGetValue(idOf(x), out var at) || now - at > Every).OrderBy(x => At.GetValueOrDefault(idOf(x)));

    public static Task MarkAsync(IDocumentStore store, string name, string id, DateTimeOffset now, CancellationToken ct) =>
        store.UpdateAsync<LookedAt>(name, l => new LookedAt(new Dictionary<string, DateTimeOffset>((l ?? Empty).At) { [id] = now }), ct);
}
