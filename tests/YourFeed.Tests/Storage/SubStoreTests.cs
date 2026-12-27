using YourFeed.Storage;

namespace YourFeed.Tests.Storage;

/// <summary>A part of a store keeps every promise of a store, and never shows or touches what is outside it.</summary>
public sealed class SubStoreTests : DocumentStoreTests, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("yourfeed-test-").FullName;
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = new();

    private IDocumentStore All => field ??= new FolderDocumentStore(_folder, _clock);

    protected override IDocumentStore Store => field ??= new SubStore(All, "users/a");

    protected override Task Pass(TimeSpan time)
    {
        _clock.Advance(time);
        return Task.CompletedTask;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Two_parts_have_nothing_in_common()
    {
        var other = new SubStore(All, "users/ab");
        await Store.TryCreateAsync("x.json", new Counter(1));
        await other.TryCreateAsync("x.json", new Counter(2));
        await other.TryCreateAsync("only-there.json", new Counter(3));

        Assert.Equal(1, (await Store.ReadAsync<Counter>("x.json"))!.Value.Value);
        Assert.Equal(["x.json"], await Store.ListAsync(""));
        Assert.Null(await Store.ReadAsync<Counter>("only-there.json"));
        Assert.NotNull(await other.TryAcquireLeaseAsync("lease.json", TimeSpan.FromSeconds(30)));
        Assert.NotNull(await Store.TryAcquireLeaseAsync("lease.json", TimeSpan.FromSeconds(30)));
    }

    [Theory]
    [InlineData("../ab/x.json")]
    [InlineData("/x.json")]
    [InlineData("")]
    public async Task No_name_leads_out_of_a_part(string name) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Store.ReadAsync<Counter>(name));
}
