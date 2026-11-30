using Microsoft.Extensions.Configuration;
using YourFeed.Storage;

namespace YourFeed.Tests.Storage;

public class StoreChoiceTests
{
    private static IDocumentStore Open(params (string, string)[] settings) => DocumentStores.Open(
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Item1, (string?)s.Item2))).Build());

    [Fact]
    public void A_folder_is_used_on_the_laptop() => Assert.IsType<FolderDocumentStore>(Open(("Storage:Folder", "data")));

    [Fact]
    public void A_container_address_means_blob_storage() =>
        Assert.IsType<BlobDocumentStore>(Open(("Storage:Blob", "https://example.blob.core.windows.net/data")));

    [Fact]
    public void Neither_or_both_is_a_mistake()
    {
        Assert.Throws<InvalidOperationException>(() => Open());
        Assert.Throws<InvalidOperationException>(() => Open(("Storage:Folder", "data"), ("Storage:Blob", "https://x.blob.core.windows.net/data")));
    }
}
