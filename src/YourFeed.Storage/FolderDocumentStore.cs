using System.Security.Cryptography;
using System.Text.Json;

namespace YourFeed.Storage;

/// <summary>Documents as files in a local folder, for development. Safe across processes on one machine.</summary>
public sealed class FolderDocumentStore(string root, TimeProvider? clock = null) : IDocumentStore
{
    public async Task<Document<T>?> ReadAsync<T>(string name, CancellationToken ct = default)
    {
        var bytes = await ReadBytesFromAsync(PathOf(name), ct);
        return bytes is null ? null : new Document<T>(JsonSerializer.Deserialize<T>(bytes, JsonSerializerOptions.Web)!, TagOf(bytes));
    }

    public Task<byte[]?> ReadBytesAsync(string name, CancellationToken ct = default) => ReadBytesFromAsync(PathOf(name), ct);

    public Task<bool> TryCreateBytesAsync(string name, byte[] content, CancellationToken ct = default) =>
        WriteBytesAsync(name, content, current => current is null, ct);

    public Task<bool> TryCreateAsync<T>(string name, T value, CancellationToken ct = default) =>
        WriteAsync(name, value, current => current is null, ct);

    public Task<bool> TryReplaceAsync<T>(string name, T value, string tag, CancellationToken ct = default) =>
        WriteAsync(name, value, current => current is not null && TagOf(current) == tag, ct);

    public async Task AppendAsync<T>(string name, IReadOnlyCollection<T> records, CancellationToken ct = default) where T : ILogRecord
    {
        var path = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var _ = await LockAsync(ct);
        await File.AppendAllBytesAsync(path, LogFormat.Write(records), ct);
    }

    public async Task<IReadOnlyList<T>> ReadLogAsync<T>(string name, CancellationToken ct = default) where T : ILogRecord =>
        LogFormat.Read<T>(await ReadBytesFromAsync(PathOf(name), ct) ?? []);

    public Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        if (!Directory.Exists(root)) return Task.FromResult<IReadOnlyList<string>>([]);
        return Task.FromResult<IReadOnlyList<string>>([.. Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name != ".lock" && !name.EndsWith(".tmp"))
            .Order(StringComparer.Ordinal)]);
    }

    public async Task<ILease?> TryAcquireLeaseAsync(string name, TimeSpan duration, CancellationToken ct = default)
    {
        var lease = new FolderLease(this, name, duration, Guid.NewGuid());
        return await lease.TryTakeAsync(held => held is null || held.Until <= Now, Now + duration, ct) ? lease : null;
    }

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    private sealed record Held(Guid Holder, DateTimeOffset Until);

    private sealed class FolderLease(FolderDocumentStore store, string name, TimeSpan duration, Guid holder) : ILease
    {
        public Task<bool> TryRenewAsync(CancellationToken ct) => TryTakeAsync(IsMine, store.Now + duration, ct);

        public Task ReleaseAsync(CancellationToken ct) => TryTakeAsync(IsMine, DateTimeOffset.MinValue, ct);

        private bool IsMine(Held? held) => held?.Holder == holder && held.Until > store.Now;

        public async Task<bool> TryTakeAsync(Func<Held?, bool> allowed, DateTimeOffset until, CancellationToken ct)
        {
            var current = await store.ReadAsync<Held>(name, ct);
            if (!allowed(current?.Value)) return false;
            var next = new Held(holder, until);
            return current is null ? await store.TryCreateAsync(name, next, ct) : await store.TryReplaceAsync(name, next, current.Tag, ct);
        }
    }

    private Task<bool> WriteAsync<T>(string name, T value, Func<byte[]?, bool> allowed, CancellationToken ct) =>
        WriteBytesAsync(name, JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web), allowed, ct);

    private async Task<bool> WriteBytesAsync(string name, byte[] content, Func<byte[]?, bool> allowed, CancellationToken ct)
    {
        var path = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var _ = await LockAsync(ct);
        if (!allowed(await ReadBytesFromAsync(path, ct))) return false;

        var temporary = path + ".tmp";
        await File.WriteAllBytesAsync(temporary, content, ct);
        File.Move(temporary, path, overwrite: true);
        return true;
    }

    private static async Task<byte[]?> ReadBytesFromAsync(string path, CancellationToken ct)
    {
        try { return await File.ReadAllBytesAsync(path, ct); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private async Task<FileStream> LockAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(root);
        while (true)
        {
            try { return new FileStream(Path.Combine(root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { await Task.Delay(5, ct); }
        }
    }

    private static string TagOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private string PathOf(string name) => Path.Combine(root, DocumentName.Check(name));
}
