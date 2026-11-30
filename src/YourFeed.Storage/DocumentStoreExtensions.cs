namespace YourFeed.Storage;

public static class DocumentStoreExtensions
{
    /// <summary>
    /// Reads, changes and writes a document. When another writer got there first, the document is
    /// read again and the change re-applied. The change may run more than once, and returning the
    /// same instance means there is nothing to write.
    /// </summary>
    public static async Task<T> UpdateAsync<T>(
        this IDocumentStore store, string name, Func<T?, T> change, CancellationToken ct = default) where T : class
    {
        while (true)
        {
            var current = await store.ReadAsync<T>(name, ct);
            var next = change(current?.Value);
            if (current is not null && ReferenceEquals(next, current.Value)) return next;

            var written = current is null
                ? await store.TryCreateAsync(name, next, ct)
                : await store.TryReplaceAsync(name, next, current.Tag, ct);
            if (written) return next;

            await Task.Delay(Random.Shared.Next(5, 40), ct);
        }
    }
}
