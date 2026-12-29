using Microsoft.Extensions.Time.Testing;
using MyFeed.Core;
using MyFeed.Core.Collecting;
using MyFeed.Core.Editing;
using MyFeed.Core.Reading;
using MyFeed.Storage;

namespace MyFeed.Tests.Reading;

/// <summary>Editions appear at given moments, and a reader comes and goes. Times are in Berlin, on 28 November plus days.</summary>
public sealed class ReadingDeskTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("myfeed-test-").FullName;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 27, 0, 0, 0, TimeSpan.Zero));
    private readonly FolderDocumentStore _store;

    public ReadingDeskTests() => _store = new FolderDocumentStore(_folder, _clock);

    private ReadingDesk Desk => new(_store, _clock, new LocalTime("Europe/Berlin"));

    private static DateTimeOffset At(int hour, int days = 0, int minute = 0) => new DateTimeOffset(2026, 11, 28, hour, minute, 0, TimeSpan.FromHours(1)).AddDays(days);

    private void Go(int hour, int days = 0, int minute = 0) => _clock.Advance(At(hour, days, minute) - _clock.GetUtcNow());

    /// <summary>An edition with one story per name. "s+" adds an item to a story that was there before.</summary>
    private async Task Edition(int hour, int days, params string[] stories)
    {
        Go(hour, days);
        var slot = At(hour, days);
        var tiles = new List<Tile>();
        foreach (var name in stories)
        {
            var (id, urgent) = (name.TrimEnd('+', '!'), name.EndsWith('!'));
            var item = $"{id}-{hour}-{days}";
            var source = new StorySource(item, "c", "Example", "Title " + item, "https://example.com/" + item, "", slot, slot, false);
            var story = await _store.UpdateAsync<Story>(Documents.Story(id), s => s is null
                ? new Story(id, "Story " + id, "", "", false, [source]) { FirstSeen = slot, Updated = slot }
                : s with { Sources = [.. s.Sources, source], Updated = slot });
            tiles.Add(new Tile(id, story.Title, "", "", story.Sources.Count, false, urgent) { Items = [item], Updated = story.Sources.Count > 1 });
        }
        await _store.TryCreateAsync(Documents.Edition(slot), new Edition(slot, slot, tiles, [new LeftOutItem($"out-{hour}-{days}", "Left out", null, "Example", "Marketing", "marketing")]));
    }

    private static string Shape(FrontPage page) => string.Join(" ", page.Tiles.Select(t => t.Tile.StoryId));

    /// <summary>What the browser does when the front page is opened or returned to.</summary>
    private async Task<FrontPage> Open()
    {
        var page = await Desk.FrontAsync();
        await Desk.VisitAsync(page.Newest);
        return page;
    }

    // ---- Read stories

    private static string Read(IEnumerable<TileView> tiles) => string.Join(" ", tiles.Where(t => t.IsRead).Select(t => t.Tile.StoryId));

    [Fact]
    public async Task An_opened_story_is_read_and_keeps_its_place()
    {
        await Edition(6, 0, "a", "b", "c");
        Go(7);
        Assert.Equal("", Read((await Open()).Tiles));
        await Desk.OpenedAsync("b");
        var page = await Open();
        Assert.Equal(("a b c", "b"), (Shape(page), Read(page.Tiles)));
    }

    [Fact]
    public async Task A_read_story_that_gains_something_is_unread_until_it_is_opened_again()
    {
        await Edition(6, 0, "a", "b");
        Go(7);
        await Desk.OpenedAsync("a");
        await Desk.OpenedAsync("b");
        await Edition(12, 0, "a+");
        Assert.Equal("b", Read((await Desk.FrontAsync()).Tiles));
        await Desk.OpenedAsync("a");
        Assert.Equal("a b", Read((await Desk.FrontAsync()).Tiles.OrderBy(t => t.Tile.StoryId)));
    }

    [Fact]
    public async Task What_was_read_is_marked_on_past_days_and_among_the_saved_too()
    {
        await Edition(6, 0, "a", "b");
        Go(7);
        foreach (var id in new[] { "a", "b" }) await Desk.SaveAsync(id);
        await Desk.OpenedAsync("a");
        Go(7, 3);
        Assert.Equal("a", Read((await Desk.DayAsync(new DateOnly(2026, 11, 28))).Tiles));
        Assert.Equal(["a"], (await Desk.SavedAsync()).Where(s => s.IsRead).Select(s => s.Story.Id));
    }

    [Fact]
    public async Task Saving_a_story_or_moving_past_it_does_not_mark_it_read()
    {
        await Edition(6, 0, "a");
        Go(7);
        await Desk.SaveAsync("a");
        await Desk.MarkReadAsync(At(6));
        await Desk.UndoAsync();
        Assert.Equal("", Read((await Desk.FrontAsync()).Tiles));
    }

    [Fact]
    public async Task Opening_the_old_version_while_an_edition_is_being_built_does_not_read_the_new_one()
    {
        await Edition(6, 0, "a");
        await Edition(12, 0, "a+");
        var story = (await _store.ReadAsync<Story>(Documents.Story("a")))!.Value;
        await _store.UpdateAsync<Story>(Documents.Story("a"), s => s! with { Updated = At(6) }); // Built at 12, but not written yet.
        Go(12, minute: 5);
        await Desk.OpenedAsync("a");
        await _store.UpdateAsync<Story>(Documents.Story("a"), s => story);
        Assert.Equal("", Read((await Desk.FrontAsync()).Tiles));
    }

    [Fact]
    public async Task An_old_story_opened_lately_stays_read_when_another_is_opened()
    {
        await Edition(6, 0, "a", "b");
        Go(7, 91);
        await Desk.SaveAsync("a");
        await Desk.OpenedAsync("a");
        await Desk.OpenedAsync("b");
        Assert.True((await Desk.SavedAsync()).Single().IsRead);
    }

    [Fact]
    public async Task What_was_read_is_forgotten_after_ninety_days()
    {
        await Edition(6, 0, "a", "b");
        Go(7);
        await Desk.OpenedAsync("a");
        Go(7, 91);
        await Desk.OpenedAsync("b");
        Assert.Equal(["b"], (await _store.ReadAsync<ReaderState>(Documents.ReaderState))!.Value.Read.Keys);
    }

    [Fact]
    public async Task Read_stories_are_listed_last_read_first_also_after_the_boundary_moved()
    {
        await Edition(6, 0, "a", "b", "c");
        Go(7); await Desk.OpenedAsync("a");
        Go(8); await Desk.OpenedAsync("b");
        await Desk.MarkReadAsync(At(6));
        Assert.Equal(["b", "a"], (await Desk.ReadStoriesAsync()).Stories.Select(s => s.Story.Id));
        Go(9); await Desk.OpenedAsync("a");
        Assert.Equal(["a", "b"], (await Desk.ReadStoriesAsync()).Stories.Select(s => s.Story.Id));
        Go(10, 90);
        Assert.Empty((await Desk.ReadStoriesAsync()).Stories);
    }

    [Fact]
    public async Task A_read_story_that_gains_something_is_not_listed_until_it_is_opened_again()
    {
        await Edition(6, 0, "a");
        Go(7); await Desk.OpenedAsync("a");
        await Edition(12, 0, "a+");
        Assert.Empty((await Desk.ReadStoriesAsync()).Stories);
        await Desk.OpenedAsync("a");
        Assert.Equal("a", (await Desk.ReadStoriesAsync()).Stories.Single().Story.Id);
    }

    [Fact]
    public async Task Read_stories_come_in_parts_that_neither_repeat_nor_miss_any()
    {
        var ids = Enumerable.Range(0, 50).Select(i => $"s{i}").ToArray();
        await Edition(6, 0, ids);
        Go(7);
        foreach (var id in ids) { _clock.Advance(TimeSpan.FromSeconds(1)); await Desk.OpenedAsync(id); }
        await Edition(12, 0, "s49+");

        var (seen, sizes, next) = (new List<string>(), new List<int>(), (DateTimeOffset?)null);
        do
        {
            var part = await Desk.ReadStoriesAsync(next);
            seen.AddRange(part.Stories.Select(s => s.Story.Id));
            sizes.Add(part.Stories.Count);
            next = part.Next;
        } while (next is not null);

        Assert.Equal(ids.Reverse().Skip(1), seen);
        Assert.Equal([23, 24, 2], sizes);
    }

    // ---- Read items

    /// <summary>What the edition stage and the collector write besides the edition.</summary>
    private async Task Items(params (string Id, string? Story, int Hour)[] items)
    {
        await new ItemLog(_store).AppendAsync([.. items.Select(i => new Item(i.Id, "c", i.Id, "https://example.com/" + i.Id, "", At(5), At(5)))], At(5));
        await _store.UpdateAsync<PlacedItems>(Documents.Placed, _ => new PlacedItems(items.ToDictionary(i => i.Id, i => new PlacedItems.Place(i.Story, At(i.Hour)))));
    }

    private async Task<string> ReadItems() =>
        string.Join(" ", (await Desk.DayAsync(new DateOnly(2026, 11, 28))).Items.Where(i => i.IsRead).Select(i => i.Id).Order());

    [Fact]
    public async Task Reading_a_story_reads_all_the_items_in_it_but_not_those_it_gains_later()
    {
        await Edition(6, 0, "a", "b"); await Edition(12, 0, "a+");
        Go(13);
        await Items(("a-6-0", "a", 6), ("a-12-0", "a", 12), ("b-6-0", "b", 6), ("out-6-0", null, 6));
        Assert.Equal("", await ReadItems());
        await Desk.OpenedAsync("a");
        Assert.Equal("a-12-0 a-6-0", await ReadItems());

        await Edition(18, 0, "a+");
        await Items(("a-6-0", "a", 6), ("a-12-0", "a", 12), ("a-18-0", "a", 18));
        Assert.Equal("a-12-0 a-6-0", await ReadItems());
    }

    [Fact]
    public async Task An_article_that_only_repeats_what_was_read_is_read_too()
    {
        await Edition(6, 0, "a");
        Go(7); await Desk.OpenedAsync("a");
        await Items(("a-6-0", "a", 6), ("again", "a", 12));
        await _store.UpdateAsync<PlacedItems>(Documents.Placed, p => new PlacedItems(p!.Items.ToDictionary(i => i.Key, i => i.Key == "again" ? i.Value with { Since = At(6) } : i.Value)));
        Assert.Equal("a-6-0 again", await ReadItems());
    }

    [Fact]
    public async Task Opening_an_original_reads_only_that_item()
    {
        await Edition(6, 0, "a"); await Edition(12, 0, "a+");
        Go(13);
        await Items(("a-6-0", "a", 6), ("a-12-0", "a", 12), ("out-6-0", null, 6));
        Assert.Null(await Desk.OpenedItemAsync("a-6-0"));
        Assert.Null(await Desk.OpenedItemAsync("out-6-0"));

        Assert.Equal("a-6-0 out-6-0", await ReadItems());
        var front = await Desk.FrontAsync();
        Assert.Equal(("", "out-6-0"), (Read(front.Tiles), string.Join(" ", front.LeftOut.Where(i => i.IsRead).Select(i => i.Item.ItemId))));
        Assert.Equal(["a-6-0"], (await Desk.StoryAsync("a"))!.Sources.Where(s => s.IsRead).Select(s => s.Source.ItemId));
    }

    [Fact]
    public async Task A_story_is_read_once_the_last_of_its_originals_was_opened()
    {
        await Edition(6, 0, "a", "b"); await Edition(12, 0, "a+");
        Go(13);
        await Items(("a-6-0", "a", 6), ("a-12-0", "a", 12), ("b-6-0", "b", 6));
        await Desk.OpenedItemAsync("a-6-0");
        Assert.Equal("a", await Desk.OpenedItemAsync("a-12-0"));
        Assert.Equal("a", await Desk.OpenedItemAsync("a-12-0"));
        Assert.Equal("a", Read((await Desk.FrontAsync()).Tiles));
        Assert.Equal([("open", "a")], (await _store.ReadLogAsync<ReaderEvent>(Documents.Events(_clock.GetUtcNow()))).Select(e => (e.Kind, e.Subject)));
    }

    [Fact]
    public async Task Of_a_read_story_that_grew_only_the_new_original_is_missing()
    {
        await Edition(6, 0, "a"); Go(7);
        await Desk.OpenedAsync("a");
        await Edition(12, 0, "a+"); Go(13);
        await Items(("a-6-0", "a", 6), ("a-12-0", "a", 12));
        Assert.Equal("a", await Desk.OpenedItemAsync("a-12-0"));
        Assert.Equal("a", Read((await Desk.FrontAsync()).Tiles));
    }

    [Fact]
    public async Task Opened_originals_are_forgotten_after_ninety_days()
    {
        Go(7); await Desk.OpenedItemAsync("one");
        Go(7, 91); await Desk.OpenedItemAsync("two");
        await Desk.OpenedItemAsync("../state");
        Assert.Equal(["two"], (await _store.ReadAsync<ReaderState>(Documents.ReaderState))!.Value.ReadItems.Keys);
    }

    // ---- Since the last visit

    [Fact]
    public async Task The_first_visit_shows_the_last_seven_days()
    {
        await Edition(6, -0, "a");
        await Edition(6, 1, "b");
        Go(7, 1);
        Assert.Equal("b a", Shape(await Open()));
    }

    [Fact]
    public async Task Reloading_and_returning_from_a_story_shows_the_same_stories()
    {
        await Edition(6, 0, "a", "b");
        Go(7);
        var first = Shape(await Open());
        await Desk.OpenedAsync("a");
        Go(7, minute: 30);
        Assert.Equal(first, Shape(await Open()));
        Assert.Equal("a b", Shape(await Open()));
    }

    [Fact]
    public async Task A_visit_after_more_than_four_hours_starts_where_the_last_one_ended()
    {
        await Edition(6, 0, "a");
        Go(7); await Open();
        await Edition(12, 0, "b");
        Assert.Equal("b", Shape(await Open()));
    }

    [Fact]
    public async Task Within_four_hours_it_is_the_same_visit()
    {
        await Edition(6, 0, "a");
        Go(9); await Open();
        await Edition(12, 0, "b");
        Assert.Equal("b a", Shape(await Open()));
    }

    [Fact]
    public async Task Activity_in_a_story_keeps_the_visit_going()
    {
        await Edition(6, 0, "a");
        Go(7); await Open();
        Go(10); await Desk.OpenedAsync("a");
        Go(13);
        Assert.Equal("a", Shape(await Open()));
    }

    [Fact]
    public async Task A_new_visit_with_nothing_new_is_empty_and_stays_empty()
    {
        await Edition(6, 0, "a");
        Go(7); await Open();
        Go(20);
        Assert.Empty((await Open()).Tiles);
        Assert.Empty((await Open()).Tiles);
    }

    [Fact]
    public async Task Missed_days_are_merged_without_repeats_in_their_newest_version()
    {
        await Edition(6, 0, "seen"); Go(7); await Open();
        await Edition(6, 1, "a", "b");
        await Edition(6, 2, "c", "a+");
        Go(7, 2);
        var page = await Open();

        Assert.Equal("c a b", Shape(page).Replace("a c b", "c a b"));
        Assert.Equal(2, page.Tiles.Single(t => t.Tile.StoryId == "a").Tile.Posts);
    }

    [Fact]
    public async Task The_best_of_each_edition_comes_before_the_rest_of_any()
    {
        await Edition(6, 1, "big", "small1", "small2");
        await Edition(6, 2, "today", "minor");
        Go(7, 2);
        Assert.Equal("today big minor small1 small2", Shape(await Open()));
    }

    [Fact]
    public async Task What_needs_action_is_first_whichever_edition_it_came_in()
    {
        await Edition(6, 1, "a", "urgent!");
        await Edition(6, 2, "b", "c");
        Go(7, 2);
        Assert.Equal("urgent b a c", Shape(await Open()));
    }

    [Fact]
    public async Task An_edition_that_appears_after_the_page_was_loaded_is_not_lost()
    {
        await Edition(6, 0, "a");
        Go(7);
        var page = await Desk.FrontAsync();
        await Edition(12, 0, "b");
        await Desk.VisitAsync(page.Newest);
        Go(20);

        Assert.Equal("b", Shape(await Open()));
    }

    // ---- Mark read

    [Fact]
    public async Task Mark_read_moves_to_the_newest_edition_on_the_page()
    {
        await Edition(6, 0, "a");
        Go(7);
        var page = await Open();
        await Edition(12, 0, "b");
        await Desk.MarkReadAsync(page.Newest!.Value);

        Assert.Equal("b", Shape(await Open()));
    }

    [Fact]
    public async Task Undo_restores_what_was_there()
    {
        await Edition(6, 0, "a");
        Go(7);
        var page = await Open();
        await Desk.MarkReadAsync(page.Newest!.Value);
        Assert.True((await Desk.FrontAsync()).CanUndo);

        await Desk.UndoAsync();

        var after = await Open();
        Assert.Equal(("a", false), (Shape(after), after.CanUndo));
    }

    [Fact]
    public async Task Undo_without_a_mark_changes_nothing()
    {
        await Edition(6, 0, "a");
        Go(7); await Open();
        await Desk.UndoAsync();
        Assert.Equal("a", Shape(await Open()));
    }

    [Fact]
    public async Task Pressing_mark_read_twice_can_still_be_undone()
    {
        await Edition(6, 0, "a");
        Go(7);
        var newest = (await Open()).Newest!.Value;
        await Desk.MarkReadAsync(newest);
        await Desk.MarkReadAsync(newest);
        await Desk.UndoAsync();
        Assert.Equal("a", Shape(await Open()));
    }

    [Fact]
    public async Task An_old_page_cannot_move_the_boundary_back()
    {
        await Edition(6, 0, "a"); Go(7);
        var old = (await Open()).Newest!.Value;
        await Edition(12, 0, "b");
        await Desk.MarkReadAsync((await Open()).Newest!.Value);
        await Desk.MarkReadAsync(old);
        Assert.Empty((await Open()).Tiles);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(3000)]
    public async Task The_boundary_cannot_move_past_the_newest_edition(int days)
    {
        await Edition(6, 0, "a"); Go(7); await Open();
        await Desk.MarkReadAsync(At(6, days));
        await Desk.VisitAsync(At(6, days));
        await Edition(12, 0, "b");
        Assert.Equal("b", Shape(await Open()));
    }

    [Fact]
    public async Task After_undo_a_forgotten_page_is_left_behind_as_usual()
    {
        await Edition(6, 0, "a"); Go(7);
        await Desk.MarkReadAsync((await Open()).Newest!.Value);
        await Desk.UndoAsync();
        await Open();
        await Edition(12, 0, "b");
        Assert.Equal("b", Shape(await Open()));
    }

    [Fact]
    public async Task Two_devices_at_the_same_moment_both_keep_their_changes()
    {
        await Edition(6, 0, "a", "b", "c", "d", "e"); Go(7);
        var page = await Open();

        await Task.WhenAll(
            Desk.SaveAsync("a"), Desk.SaveAsync("b"), Desk.SaveAsync("c"), Desk.SaveAsync("d"), Desk.SaveAsync("e"),
            Desk.MarkReadAsync(page.Newest!.Value), Desk.OpenedAsync("a"), Desk.KeepAsync("out-6-0"));

        var after = await Desk.FrontAsync();
        Assert.Equal((5, 0), (after.Saved, after.Tiles.Count));
    }

    [Fact]
    public async Task What_one_device_read_is_read_on_the_other()
    {
        await Edition(6, 0, "a"); Go(7);
        var onPhone = await Open();
        var onDesktop = await Open();
        await Desk.MarkReadAsync(onPhone.Newest!.Value);
        Assert.Empty((await Desk.FrontAsync()).Tiles);
        Assert.Equal("a", Shape(onDesktop));
    }

    [Fact]
    public async Task What_was_marked_read_stays_read_even_if_an_older_page_was_shown_before()
    {
        await Edition(6, 0, "a"); Go(7); await Open();
        await Edition(9, 0, "b");
        await Desk.MarkReadAsync(At(9));
        Go(20);
        Assert.Empty((await Open()).Tiles);
    }

    [Fact]
    public async Task An_older_page_left_open_on_another_device_does_not_bring_stories_back()
    {
        await Edition(6, 0, "a"); Go(7);
        var old = (await Open()).Newest;
        await Edition(9, 0, "b"); await Open();
        await Desk.VisitAsync(old);
        Go(20);
        Assert.Empty((await Open()).Tiles);
    }

    // ---- Updated stories

    [Fact]
    public async Task A_story_seen_before_that_gained_a_source_is_marked_updated()
    {
        await Edition(6, 0, "a", "b"); Go(7); await Open();
        await Edition(12, 0, "a+", "c");
        var tiles = (await Open()).Tiles.ToDictionary(t => t.Tile.StoryId, t => t.IsUpdated);
        Assert.Equal((true, false), (tiles["a"], tiles["c"]));
    }

    [Fact]
    public async Task A_story_that_grew_before_it_was_ever_seen_is_simply_new()
    {
        await Edition(6, 0, "a");
        await Edition(12, 0, "a+");
        Assert.False((await Open()).Tiles.Single().IsUpdated);
    }

    [Fact]
    public async Task The_sources_added_since_are_marked_new_on_the_story_page()
    {
        await Edition(6, 0, "a"); Go(7); await Open();
        await Edition(12, 0, "a+"); await Open();

        var page = (await Desk.StoryAsync("a"))!;
        Assert.Equal([false, true], page.Sources.Select(s => s.IsNew));
    }

    [Fact]
    public async Task In_a_story_that_is_new_itself_no_source_is_marked()
    {
        await Edition(6, 0, "a"); await Edition(12, 0, "a+"); await Open();
        Assert.All((await Desk.StoryAsync("a"))!.Sources, s => Assert.False(s.IsNew));
    }

    [Fact]
    public async Task A_story_that_does_not_exist_is_nothing() => Assert.Null(await Desk.StoryAsync("nothing"));

    // ---- Past days

    [Fact]
    public async Task A_day_shows_its_stories_and_items_and_changes_nothing()
    {
        await Edition(6, 0, "a"); await Edition(18, 0, "b"); await Edition(6, 1, "c");
        Go(7, 1);
        await Open();
        await new ItemLog(_store).AppendAsync([new Item("a-6-0", "c", "Title", null, "", At(5), At(5)), new Item("lost", "c", "Not in a story", null, "", At(8), At(8))], At(5));
        await _store.UpdateAsync<PlacedItems>(Documents.Placed, _ => new PlacedItems(new Dictionary<string, PlacedItems.Place> { ["a-6-0"] = new("a", At(6)) }));

        var day = await Desk.DayAsync(new DateOnly(2026, 11, 28));

        Assert.Equal(["b", "a"], day.Tiles.Select(t => t.Tile.StoryId));
        Assert.Equal([("lost", null), ("a-6-0", "a")], day.Items.Select(i => (i.Id, i.StoryId)));
        Assert.Equal("c b a", Shape(await Open()));
    }

    [Fact]
    public async Task Looking_at_days_for_hours_does_not_move_the_boundary()
    {
        await Edition(6, 0, "a"); Go(7); await Open();
        await Edition(12, 0, "b");
        await Desk.DayAsync(new DateOnly(2026, 11, 28));
        Assert.Equal("b", Shape(await Open()));
    }

    [Fact]
    public async Task The_menu_lists_the_last_seven_days_with_their_number_of_stories()
    {
        await Edition(6, 0, "a", "b"); await Edition(18, 0, "a+"); await Edition(6, 1, "c");
        Go(7, 1);
        var days = (await Desk.FrontAsync()).Days;

        Assert.Equal(7, days.Count);
        Assert.Equal((new DateOnly(2026, 11, 29), 1), (days[0].Date, days[0].Stories));
        Assert.Equal((new DateOnly(2026, 11, 28), 2), (days[1].Date, days[1].Stories));
        Assert.Equal(0, days[6].Stories);
    }

    [Fact]
    public async Task A_day_without_anything_is_empty()
    {
        var day = await Desk.DayAsync(new DateOnly(2020, 1, 1));
        Assert.Empty(day.Tiles);
        Assert.Empty(day.Items);
    }

    // ---- Saved

    [Fact]
    public async Task Saved_stories_are_listed_newest_first_also_long_after()
    {
        await Edition(6, 0, "a", "b");
        Go(7); await Desk.SaveAsync("a");
        Go(8); await Desk.SaveAsync("b");
        Go(8, 200);

        Assert.Equal(["b", "a"], (await Desk.SavedAsync()).Select(s => s.Story.Id));
        Assert.Equal(2, (await Desk.FrontAsync()).Saved);
    }

    [Fact]
    public async Task A_saved_story_can_be_unsaved_and_saving_twice_is_saving_once()
    {
        await Edition(6, 0, "a", "b"); Go(7);
        await Desk.SaveAsync("a"); await Desk.SaveAsync("a"); await Desk.SaveAsync("b");
        await Desk.UnsaveAsync("a");

        Assert.Equal(["b"], (await Desk.SavedAsync()).Select(s => s.Story.Id));
        Assert.True((await Desk.StoryAsync("b"))!.IsSaved);
        Assert.False((await Desk.StoryAsync("a"))!.IsSaved);
    }

    [Fact]
    public async Task A_story_that_does_not_exist_cannot_be_saved()
    {
        Assert.False(await Desk.SaveAsync("nothing"));
        Assert.Empty(await Desk.SavedAsync());
    }

    [Fact]
    public async Task Saving_again_does_not_move_a_story_to_the_top()
    {
        await Edition(6, 0, "a", "b");
        Go(7); await Desk.SaveAsync("a");
        Go(8); await Desk.SaveAsync("b");
        Go(9); await Desk.SaveAsync("a");
        Assert.Equal(["b", "a"], (await Desk.SavedAsync()).Select(s => s.Story.Id));
    }

    // ---- Left out

    [Fact]
    public async Task What_was_left_out_since_the_last_visit_is_shown()
    {
        await Edition(6, 0, "a"); Go(7); await Open();
        await Edition(12, 0, "b"); await Edition(18, 0, "c");
        Assert.Equal(["out-18-0", "out-12-0"], (await Open()).LeftOut.Select(i => i.Item.ItemId));
    }

    [Fact]
    public async Task A_kept_item_is_marked_and_remembered()
    {
        await Edition(6, 0, "a"); Go(7);
        await Desk.KeepAsync("out-6-0");

        Assert.True((await Open()).LeftOut.Single().IsKept);
        Assert.Contains("out-6-0", (await _store.ReadAsync<ReaderState>(Documents.ReaderState))!.Value.Kept.Keys);
    }

    // ---- Events

    [Fact]
    public async Task What_the_reader_does_is_recorded()
    {
        await Edition(6, 0, "a"); Go(7);
        await Desk.OpenedAsync("a");
        await Desk.SaveAsync("a");
        await Desk.KeepAsync("out-6-0");

        var events = await _store.ReadLogAsync<ReaderEvent>(Documents.Events(_clock.GetUtcNow()));
        Assert.Equal([("open", "a"), ("save", "a"), ("keep", "out-6-0")], events.Select(e => (e.Kind, e.Subject)));
    }

    [Fact]
    public async Task Opening_a_story_that_does_not_exist_is_not_recorded()
    {
        await Desk.OpenedAsync("nothing");
        Assert.Empty(await _store.ReadLogAsync<ReaderEvent>(Documents.Events(_clock.GetUtcNow())));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
