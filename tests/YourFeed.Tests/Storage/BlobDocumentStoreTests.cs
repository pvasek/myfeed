using Azure.Storage.Blobs;
using Testcontainers.Azurite;
using YourFeed.Storage;

namespace YourFeed.Tests.Storage;

public sealed class Azurite : IAsyncLifetime
{
    private readonly AzuriteContainer _azurite =
        new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest").WithCommand("--skipApiVersionCheck").Build();

    public Task InitializeAsync() => _azurite.StartAsync();

    public Task DisposeAsync() => _azurite.DisposeAsync().AsTask();

    public BlobContainerClient NewContainer()
    {
        var container = new BlobContainerClient(_azurite.GetConnectionString(), "test-" + Guid.NewGuid().ToString("n"));
        container.Create();
        return container;
    }
}

public sealed class BlobDocumentStoreTests(Azurite azurite) : DocumentStoreTests, IClassFixture<Azurite>
{
    private readonly BlobContainerClient _container = azurite.NewContainer();

    protected override IDocumentStore Store => field ??= new BlobDocumentStore(_container);

    [Fact]
    public async Task A_log_larger_than_one_append_is_stored_whole()
    {
        var records = Enumerable.Range(0, 60).Select(i => new Entry(i.ToString(), new string('x', 100_000))).ToList();

        await Store.AppendAsync("big.jsonl", records);

        Assert.Equal(60, (await Store.ReadLogAsync<Entry>("big.jsonl")).Count);
    }

    [Fact]
    public async Task Concurrent_appends_are_all_kept()
    {
        await Task.WhenAll(Enumerable.Range(0, 15).Select(i => Store.AppendAsync("log.jsonl", [new Entry(i.ToString(), "x")])));

        Assert.Equal(15, (await Store.ReadLogAsync<Entry>("log.jsonl")).Count);
    }
}
