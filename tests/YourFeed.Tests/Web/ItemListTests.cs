using System.Net.Http.Json;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Core.Reading;
using YourFeed.Storage;

namespace YourFeed.Tests.Web;

public sealed class ItemListTests : IDisposable
{
    private readonly WebApp _app = new();

    [Fact]
    public async Task Items_of_the_last_seven_days_are_listed_by_day_newest_first()
    {
        _app.Clock.SetUtcNow(At("2026-11-28T12:00Z"));
        await _app.Store.TryCreateAsync(Documents.Channels, new ChannelList([new Channel("c", ChannelKind.Feed, "https://example.com/feed", "Example")]));
        await Add("old", "2026-11-20T12:00Z");
        await Add("yesterday", "2026-11-27T10:00Z");
        await Add("morning", "2026-11-28T06:00Z");
        await Add("noon", "2026-11-28T11:00Z");

        var list = await List();

        Assert.Equal(["2026-11-28", "2026-11-27"], list.Days.Select(d => d.Date));
        Assert.Equal(["noon", "morning"], list.Days[0].Items.Select(i => i.Title));
        var first = list.Days[0].Items[0];
        Assert.Equal(("Example", "https://example.com/noon", At("2026-11-28T11:00Z")), (first.Source, first.Link, first.Published));
    }

    [Theory]
    [InlineData("2026-11-27T22:59Z", "2026-11-27")]
    [InlineData("2026-11-27T23:01Z", "2026-11-28")]
    [InlineData("2026-10-24T21:59Z", "2026-10-24")] // summer time, the day before the clocks change
    [InlineData("2026-10-24T22:01Z", "2026-10-25")]
    [InlineData("2026-10-25T22:59Z", "2026-10-25")] // winter time, later the same day
    public async Task Days_follow_the_configured_time_zone(string published, string day)
    {
        _app.Settings["TimeZone"] = "Europe/Berlin";
        _app.Clock.SetUtcNow(At(published).AddHours(2));
        await Add("item", published);

        Assert.Equal(day, Assert.Single((await List()).Days).Date);
    }

    [Fact]
    public async Task What_was_read_is_marked()
    {
        _app.Clock.SetUtcNow(At("2026-11-28T12:00Z"));
        foreach (var name in new[] { "original", "in-a-story", "unread" }) await Add(name, "2026-11-28T06:00Z");
        await _app.Store.TryCreateAsync(Documents.Placed, new PlacedItems(new Dictionary<string, PlacedItems.Place> { ["in-a-story"] = new("s", At("2026-11-28T07:00Z")) }));
        await _app.Store.TryCreateAsync(Documents.ReaderState, new ReaderState
        {
            ReadItems = new Dictionary<string, DateTimeOffset> { ["original"] = At("2026-11-28T08:00Z") },
            Read = new Dictionary<string, ReaderState.Opening> { ["s"] = new(At("2026-11-28T07:00Z"), At("2026-11-28T08:00Z")) },
        });
        Assert.Equal(["in-a-story", "original"], (await List()).Days.Single().Items.Where(i => i.IsRead).Select(i => i.Title).Order());
    }

    private Task Add(string title, string published) => new ItemLog(_app.Store).AppendAsync(
        [new Item(title, "c", title, "https://example.com/" + title, "", At(published), At(published))], At(published));

    private async Task<ListResponse> List() => (await _app.CreateClient().GetFromJsonAsync<ListResponse>("/api/items"))!;

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time);

    private sealed record ListResponse(List<Day> Days, List<LeftOutItem> LeftOut);
    private sealed record Day(string Date, List<ListedItem> Items);
    private sealed record ListedItem(string Title, string? Link, string Source, DateTimeOffset Published, bool IsRead);

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Left_out_items_are_listed_apart_with_their_reason()
    {
        _app.Clock.SetUtcNow(At("2026-11-28T12:00Z"));
        await Add("kept", "2026-11-28T10:00Z");
        await Add("out", "2026-11-28T11:00Z");
        await new YourFeed.Core.Editing.VerdictLog(_app.Store).AppendAsync(
            [new YourFeed.Core.Editing.Verdict("out", false, "Marketing", [], YourFeed.Core.Editing.ItemKind.Article, false)], new DateOnly(2026, 11, 28));

        var list = await List();

        Assert.Equal(["kept"], list.Days.Single().Items.Select(i => i.Title));
        Assert.Equal([("out", "Marketing")], list.LeftOut.Select(i => (i.Title, i.Reason)));
    }

    private sealed record LeftOutItem(string Title, string Reason);

    [Fact]
    public async Task Items_about_the_same_page_are_listed_once_with_every_source()
    {
        _app.Clock.SetUtcNow(At("2026-11-28T12:00Z"));
        await _app.Store.TryCreateAsync(Documents.Channels, new ChannelList([
            new Channel("a", ChannelKind.Feed, "https://a.example/feed", "A"), new Channel("b", ChannelKind.Feed, "https://b.example/feed", "B")]));
        foreach (var (id, hour) in new[] { ("a", "10"), ("b", "11") })
            await new ItemLog(_app.Store).AppendAsync([new Item(id, id, "Same page", "https://example.com/x?utm_source=" + id, "", At($"2026-11-28T{hour}:00Z"), At($"2026-11-28T{hour}:00Z"))], At($"2026-11-28T{hour}:00Z"));

        var item = Assert.Single((await List()).Days.Single().Items);

        Assert.Equal("A, B", item.Source);
    }
}
