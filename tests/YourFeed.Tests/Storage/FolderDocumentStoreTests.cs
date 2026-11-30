using YourFeed.Storage;

namespace YourFeed.Tests.Storage;

public sealed class FolderDocumentStoreTests : DocumentStoreTests, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("yourfeed-test-").FullName;

    protected override IDocumentStore Store => field ??= new FolderDocumentStore(_folder, _clock);

    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = new();

    protected override Task Pass(TimeSpan time)
    {
        _clock.Advance(time);
        return Task.CompletedTask;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task An_append_cut_off_by_a_crash_loses_only_that_record()
    {
        await Store.AppendAsync("log.jsonl", [new Entry("1", "a")]);
        await File.AppendAllTextAsync(Path.Combine(_folder, "log.jsonl"), "{\"id\":\"2\",\"te");
        await Store.AppendAsync("log.jsonl", [new Entry("3", "c")]);

        Assert.Equal(["a", "c"], (await Store.ReadLogAsync<Entry>("log.jsonl")).Select(e => e.Text));
    }
}
