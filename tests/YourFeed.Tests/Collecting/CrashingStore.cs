using YourFeed.Storage;

namespace YourFeed.Tests.Collecting;

public sealed class CrashException : Exception;

/// <summary>A store that dies on the first write to a name with the given prefix, as if the process had been killed.</summary>
public sealed class CrashingStore(IDocumentStore inner) : IDocumentStore
{
    public required string CrashOn { get; init; }

    private void Check(string name)
    {
        if (name.StartsWith(CrashOn, StringComparison.Ordinal)) throw new CrashException();
    }

    public Task<Document<T>?> ReadAsync<T>(string name, CancellationToken ct) => inner.ReadAsync<T>(name, ct);
    public Task<byte[]?> ReadBytesAsync(string name, CancellationToken ct) => inner.ReadBytesAsync(name, ct);
    public Task<bool> TryCreateBytesAsync(string name, byte[] content, CancellationToken ct) { Check(name); return inner.TryCreateBytesAsync(name, content, ct); }
    public Task<bool> TryCreateAsync<T>(string name, T value, CancellationToken ct) { Check(name); return inner.TryCreateAsync(name, value, ct); }
    public Task<bool> TryReplaceAsync<T>(string name, T value, string tag, CancellationToken ct) { Check(name); return inner.TryReplaceAsync(name, value, tag, ct); }
    public Task AppendAsync<T>(string name, IReadOnlyCollection<T> records, CancellationToken ct) where T : ILogRecord { Check(name); return inner.AppendAsync(name, records, ct); }
    public Task<IReadOnlyList<T>> ReadLogAsync<T>(string name, CancellationToken ct) where T : ILogRecord => inner.ReadLogAsync<T>(name, ct);
    public Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct) => inner.ListAsync(prefix, ct);
    public Task<ILease?> TryAcquireLeaseAsync(string name, TimeSpan duration, CancellationToken ct) => inner.TryAcquireLeaseAsync(name, duration, ct);
}
