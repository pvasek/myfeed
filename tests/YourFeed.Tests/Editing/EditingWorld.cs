using Microsoft.Extensions.Time.Testing;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Storage;

namespace YourFeed.Tests.Editing;

/// <summary>Editing over a temporary folder, a scripted Claude and a clock the test controls.</summary>
public sealed class EditingWorld : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("yourfeed-test-").FullName;

    public EditingWorld() => Store = new FolderDocumentStore(_folder, Clock);

    public IDocumentStore Store { get; set; }
    public FakeClaude Claude { get; } = new();
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 11, 28, 4, 0, 0, TimeSpan.Zero));
    public DateTimeOffset Now => Clock.GetUtcNow();

    public async Task<Item> Collected(string id, string? title = null, string? link = "", string channel = "c", string excerpt = "")
    {
        var item = new Item(id, channel, title ?? "Title " + id, link == "" ? $"https://example.com/{id}" : link, excerpt, Now, Now);
        await new ItemLog(Store).AppendAsync([item], Now);
        return item;
    }

    public ClaudeSteps Steps => new(Claude, Store, Clock);

    public Task Screen() => new Screening(Store, Steps, Clock).RunAsync();

    public async Task<Verdict> VerdictOf(string id) =>
        (await new VerdictLog(Store).ReadAsync(DateOnly.MinValue, DateOnly.MaxValue)).Single(v => v.Id == id);

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
