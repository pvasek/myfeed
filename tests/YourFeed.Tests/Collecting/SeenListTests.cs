using YourFeed.Core;
using YourFeed.Storage;

namespace YourFeed.Tests.Collecting;

public sealed class SeenListTests : IDisposable
{
    private const string Feed = "https://example.com/feed.xml";
    private readonly CollectingWorld _world = new();

    private Task<string[]> Titles() => _world.Items().ContinueWith(t => t.Result.Select(i => i.Title).ToArray());

    private void Serve(params (string, string, string)[] entries) => _world.Web.Serve(Feed, Feeds.Rss(entries));

    private static readonly (string, string, string) Recent = ("recent", "Recent", "Sun, 22 Nov 2026 10:00:00 GMT");
    private static readonly (string, string, string) Old = ("old", "Old", "Tue, 10 Nov 2026 10:00:00 GMT");
    private static readonly (string, string, string) Undated = ("undated", "Undated", "");
    private static readonly (string, string, string) New = ("new", "New", "Sat, 28 Nov 2026 13:00:00 GMT");

    [Fact]
    public async Task The_first_fetch_stores_only_the_last_seven_days()
    {
        await _world.Follow(Feed);
        Serve(Recent, Old, Undated);

        await _world.Collect();

        Assert.Equal(["Recent"], await Titles());
    }

    [Fact]
    public async Task What_the_first_fetch_skipped_does_not_come_later()
    {
        await _world.Follow(Feed);
        Serve(Recent, Old, Undated);
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        Serve(New, Recent, Old, Undated);

        await _world.Collect();

        Assert.Equal(["Recent", "New"], await Titles());
    }

    [Fact]
    public async Task An_undated_entry_found_later_is_stored_with_the_time_it_was_first_seen()
    {
        await _world.Follow(Feed);
        Serve(Recent);
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromHours(2));
        Serve(Undated, Recent);

        await _world.Collect();

        Assert.Equal(_world.Clock.GetUtcNow(), (await _world.Items()).Single(i => i.Title == "Undated").Published);
    }

    [Fact]
    public async Task An_entry_still_listed_months_later_does_not_come_back()
    {
        await _world.Follow(Feed);
        Serve(Recent, Undated);
        for (var month = 0; month < 7; month++)
        {
            await _world.Collect();
            _world.Clock.Advance(TimeSpan.FromDays(31));
        }
        Assert.Equal(["Recent"], await Titles());
    }

    [Fact]
    public async Task An_entry_that_disappears_for_a_month_and_returns_is_not_new()
    {
        await _world.Follow(Feed);
        Serve(Recent, Undated);
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Serve(Recent);
        await _world.Collect();
        _world.Clock.Advance(TimeSpan.FromDays(30));
        Serve(Recent, Undated);
        await _world.Collect();

        Assert.Equal(["Recent"], await Titles());
    }

    [Fact]
    public async Task An_entry_gone_for_more_than_ninety_days_is_forgotten()
    {
        var channel = await _world.Follow(Feed);
        Serve(Recent, Old);
        await _world.Collect();
        Serve(Recent);
        _world.Clock.Advance(TimeSpan.FromDays(91));
        await _world.Collect();

        var seen = await _world.Store.ReadAsync<SeenList>(Documents.Seen(channel.Id));
        Assert.Equal(["recent"], seen!.Value.LastListed.Keys);
    }

    [Fact]
    public async Task An_old_entry_under_a_new_identifier_is_not_new()
    {
        await _world.Follow(Feed);
        Serve(Recent);
        await _world.Collect();
        Serve(Recent, ("old-renamed", "Old renamed", "Sun, 04 Oct 2026 10:00:00 GMT"));
        await _world.Collect();

        Assert.Equal(["Recent"], await Titles());
    }

    [Fact]
    public async Task A_date_in_the_future_becomes_the_time_it_was_seen()
    {
        await _world.Follow(Feed);
        Serve(("f", "Future", "Sat, 28 Nov 2099 10:00:00 GMT"));
        await _world.Collect();

        Assert.Equal(_world.Clock.GetUtcNow(), Assert.Single(await _world.Items()).Published);
    }

    [Fact]
    public async Task A_crash_after_storing_items_loses_nothing_and_shows_nothing_twice()
    {
        await _world.Follow(Feed);
        Serve(Recent);
        var real = _world.Store;
        _world.Store = new CrashingStore(real) { CrashOn = "index/seen/" };
        await Assert.ThrowsAsync<CrashException>(() => _world.Collect());
        _world.Store = real;
        _world.Clock.Advance(TimeSpan.FromHours(12));

        await _world.Collect();

        Assert.Equal(["Recent"], await Titles());
    }

    [Fact]
    public async Task A_crash_before_storing_items_loses_nothing()
    {
        await _world.Follow(Feed);
        Serve(Recent);
        var real = _world.Store;
        _world.Store = new CrashingStore(real) { CrashOn = "items/" };
        await Assert.ThrowsAsync<CrashException>(() => _world.Collect());
        _world.Store = real;

        await _world.Collect();

        Assert.Equal(["Recent"], await Titles());
    }

    public void Dispose() => _world.Dispose();
}
