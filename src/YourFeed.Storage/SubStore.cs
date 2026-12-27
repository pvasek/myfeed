namespace YourFeed.Storage;

/// <summary>A part of a store that looks like a whole one. Nothing outside it can be named.</summary>
public sealed class SubStore(IDocumentStore all, string folder) : IDocumentStore
{
    private readonly string _prefix = DocumentName.Check(folder) + "/";

    private string In(string name) => _prefix + DocumentName.Check(name);

    public Task<Document<T>?> ReadAsync<T>(string name, CancellationToken ct = default) => all.ReadAsync<T>(In(name), ct);

    public Task<bool> TryCreateAsync<T>(string name, T value, CancellationToken ct = default) => all.TryCreateAsync(In(name), value, ct);

    public Task<bool> TryReplaceAsync<T>(string name, T value, string tag, CancellationToken ct = default) => all.TryReplaceAsync(In(name), value, tag, ct);

    public Task<byte[]?> ReadBytesAsync(string name, CancellationToken ct = default) => all.ReadBytesAsync(In(name), ct);

    public Task<bool> TryCreateBytesAsync(string name, byte[] content, CancellationToken ct = default) => all.TryCreateBytesAsync(In(name), content, ct);

    public Task AppendAsync<T>(string name, IReadOnlyCollection<T> records, CancellationToken ct = default) where T : ILogRecord => all.AppendAsync(In(name), records, ct);

    public Task<IReadOnlyList<T>> ReadLogAsync<T>(string name, CancellationToken ct = default) where T : ILogRecord => all.ReadLogAsync<T>(In(name), ct);

    public async Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default) =>
        [.. (await all.ListAsync(_prefix + prefix, ct)).Select(name => name[_prefix.Length..])];

    public Task<ILease?> TryAcquireLeaseAsync(string name, TimeSpan duration, CancellationToken ct = default) => all.TryAcquireLeaseAsync(In(name), duration, ct);
}
