using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;

namespace YourFeed.Storage;

/// <summary>Documents as block blobs and logs as append blobs, in one container.</summary>
public sealed class BlobDocumentStore(BlobContainerClient container) : IDocumentStore
{
    private const int MaxAppend = 4 * 1024 * 1024;

    public async Task<Document<T>?> ReadAsync<T>(string name, CancellationToken ct = default)
    {
        try
        {
            var blob = (await container.GetBlobClient(DocumentName.Check(name)).DownloadContentAsync(ct)).Value;
            return new Document<T>(blob.Content.ToObjectFromJson<T>(JsonSerializerOptions.Web)!, blob.Details.ETag.ToString());
        }
        catch (RequestFailedException e) when (e.Status == 404) { return null; }
    }

    public async Task<byte[]?> ReadBytesAsync(string name, CancellationToken ct = default)
    {
        try { return (await container.GetBlobClient(DocumentName.Check(name)).DownloadContentAsync(ct)).Value.Content.ToArray(); }
        catch (RequestFailedException e) when (e.Status == 404) { return null; }
    }

    public Task<bool> TryCreateBytesAsync(string name, byte[] content, CancellationToken ct = default) =>
        UploadAsync(name, new BinaryData(content), "application/octet-stream", new BlobRequestConditions { IfNoneMatch = ETag.All }, ct);

    public Task<bool> TryCreateAsync<T>(string name, T value, CancellationToken ct = default) =>
        WriteAsync(name, value, new BlobRequestConditions { IfNoneMatch = ETag.All }, ct);

    public Task<bool> TryReplaceAsync<T>(string name, T value, string tag, CancellationToken ct = default) =>
        WriteAsync(name, value, new BlobRequestConditions { IfMatch = new ETag(tag) }, ct);

    public async Task AppendAsync<T>(string name, IReadOnlyCollection<T> records, CancellationToken ct = default) where T : ILogRecord
    {
        var blob = container.GetAppendBlobClient(DocumentName.Check(name));
        // Whole records per append, so a crash in between never leaves half a record.
        foreach (var part in Parts(records))
        {
            try { await blob.AppendBlockAsync(new MemoryStream(part), cancellationToken: ct); }
            catch (RequestFailedException e) when (e.Status == 404)
            {
                await blob.CreateIfNotExistsAsync(cancellationToken: ct);
                await blob.AppendBlockAsync(new MemoryStream(part), cancellationToken: ct);
            }
        }
    }

    public async Task<IReadOnlyList<T>> ReadLogAsync<T>(string name, CancellationToken ct = default) where T : ILogRecord
    {
        try
        {
            var content = await container.GetBlobClient(DocumentName.Check(name)).DownloadContentAsync(ct);
            return LogFormat.Read<T>(content.Value.Content.ToArray());
        }
        catch (RequestFailedException e) when (e.Status == 404) { return []; }
    }

    public async Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var names = new List<string>();
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions { Prefix = prefix }, ct)) names.Add(blob.Name);
        return [.. names.Order(StringComparer.Ordinal)];
    }

    public async Task<ILease?> TryAcquireLeaseAsync(string name, TimeSpan duration, CancellationToken ct = default)
    {
        var blob = container.GetBlockBlobClient(DocumentName.Check(name));
        try { await blob.UploadAsync(Stream.Null, new BlobUploadOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All } }, ct); }
        catch (RequestFailedException e) when (e.Status is 409 or 412) { } // it exists

        var lease = blob.GetBlobLeaseClient();
        try { await lease.AcquireAsync(duration, cancellationToken: ct); }
        catch (RequestFailedException e) when (e.Status is 409 or 412) { return null; }
        return new BlobLease(lease);
    }

    private sealed class BlobLease(BlobLeaseClient lease) : ILease
    {
        public async Task<bool> TryRenewAsync(CancellationToken ct)
        {
            try { await lease.RenewAsync(cancellationToken: ct); return true; }
            catch (RequestFailedException e) when (e.Status is 409 or 412) { return false; }
        }

        public async Task ReleaseAsync(CancellationToken ct)
        {
            try { await lease.ReleaseAsync(cancellationToken: ct); }
            catch (RequestFailedException e) when (e.Status is 409 or 412) { } // lost already
        }
    }

    private Task<bool> WriteAsync<T>(string name, T value, BlobRequestConditions conditions, CancellationToken ct) =>
        UploadAsync(name, BinaryData.FromObjectAsJson(value, JsonSerializerOptions.Web), "application/json", conditions, ct);

    private async Task<bool> UploadAsync(string name, BinaryData content, string type, BlobRequestConditions conditions, CancellationToken ct)
    {
        try
        {
            await container.GetBlobClient(DocumentName.Check(name)).UploadAsync(
                content, new BlobUploadOptions { Conditions = conditions, HttpHeaders = new BlobHttpHeaders { ContentType = type } }, ct);
            return true;
        }
        catch (RequestFailedException e) when (e.Status is 409 or 412 || (e.Status == 404 && e.ErrorCode == BlobErrorCode.BlobNotFound)) { return false; }
    }

    private static IEnumerable<byte[]> Parts<T>(IEnumerable<T> records)
    {
        var part = new MemoryStream();
        foreach (var record in records)
        {
            var line = LogFormat.Write([record]);
            if (part.Length > 0 && part.Length + line.Length > MaxAppend)
            {
                yield return part.ToArray();
                part = new MemoryStream();
            }
            part.Write(line);
        }
        if (part.Length > 0) yield return part.ToArray();
    }
}
