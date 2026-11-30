namespace YourFeed.Storage;

/// <summary>A document together with the version tag it was read at.</summary>
public sealed record Document<T>(T Value, string Tag);

/// <summary>
/// JSON documents by name. There is deliberately no unconditional write.
/// </summary>
public interface IDocumentStore
{
    Task<Document<T>?> ReadAsync<T>(string name, CancellationToken ct = default);

    /// <summary>Writes a document that doesn't exist yet. False when it already does.</summary>
    Task<bool> TryCreateAsync<T>(string name, T value, CancellationToken ct = default);

    /// <summary>Writes a document only if it is unchanged since <paramref name="tag"/> was read.</summary>
    Task<bool> TryReplaceAsync<T>(string name, T value, string tag, CancellationToken ct = default);

    Task<byte[]?> ReadBytesAsync(string name, CancellationToken ct = default);

    /// <summary>Writes a file that doesn't exist yet. False when it already does.</summary>
    Task<bool> TryCreateBytesAsync(string name, byte[] content, CancellationToken ct = default);

    /// <summary>Adds records to the end of a log, creating it when needed.</summary>
    Task AppendAsync<T>(string name, IReadOnlyCollection<T> records, CancellationToken ct = default) where T : ILogRecord;

    /// <summary>All records of a log. A repeated ID is one record: the latest content in the first place.</summary>
    Task<IReadOnlyList<T>> ReadLogAsync<T>(string name, CancellationToken ct = default) where T : ILogRecord;

    /// <summary>The names that start with a prefix, in name order.</summary>
    Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default);

    /// <summary>Takes a named lease of 15 to 60 seconds. Nothing when someone else holds it.</summary>
    Task<ILease?> TryAcquireLeaseAsync(string name, TimeSpan duration, CancellationToken ct = default);
}

public interface ILease
{
    /// <summary>Holds the lease for its full duration again. False when it was lost.</summary>
    Task<bool> TryRenewAsync(CancellationToken ct = default);

    Task ReleaseAsync(CancellationToken ct = default);
}

/// <summary>A line in an append-only log.</summary>
public interface ILogRecord
{
    string Id { get; }
}
