using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;

namespace YourFeed.Storage;

public static class DocumentStores
{
    /// <summary>Blob Storage (<c>Storage:Blob</c>, a container address) or a local folder (<c>Storage:Folder</c>).</summary>
    public static IDocumentStore Open(IConfiguration configuration) =>
        (configuration["Storage:Folder"], configuration["Storage:Blob"]) switch
        {
            ({ Length: > 0 } folder, null or "") => new FolderDocumentStore(folder),
            (null or "", { Length: > 0 } blob) => new BlobDocumentStore(new BlobContainerClient(new Uri(blob), new DefaultAzureCredential())),
            _ => throw new InvalidOperationException("Set either Storage:Folder or Storage:Blob."),
        };
}
