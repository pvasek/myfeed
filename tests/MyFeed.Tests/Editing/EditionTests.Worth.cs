using System.Text.Json;
using MyFeed.Core;
using MyFeed.Core.Asking;
using MyFeed.Core.Editing;
using MyFeed.Core.Reading;
using MyFeed.Core.Tuning;
using MyFeed.Storage;

namespace MyFeed.Tests.Editing;

/// <summary>Only what is worth the reader's time, and less of it while much is unread.</summary>
public sealed partial class EditionTests
{
    private static string Out(Edition edition) => string.Join(" ", edition.LeftOut.Select(i => i.ItemId + ":" + i.Category));

    private ReadingDesk Desk => new(_world.Store, _world.Clock, _local);

    private async Task<Story> StoryOf(Edition edition) => (await _world.Store.ReadAsync<Story>(Documents.Story(edition.Tiles[0].StoryId)))!.Value;

    [Fact]
    public async Task An_update_that_adds_nothing_leaves_the_story_as_it_was_and_read()
    {
        await Kept("a"); Go(6); Claude(new Told(null, ["a"], "The story")); await Build();
        var before = await StoryOf((await Editions())[0]);
        await Desk.OpenedAsync(before.Id);
        await Kept("b"); await Kept("c"); Go(6, days: 1);
        Claude(new Told(1, ["b"], "The same again", AddsNews: false), new Told(null, ["c"])); await Build();

        var edition = (await Editions())[1];
        Assert.Equal(("c", "b:repeat"), (Shape(edition), Out(edition)));
        Assert.Contains("The story", edition.LeftOut[0].Reason);
        var after = await StoryOf((await Editions())[0]);
        Assert.Equal((before.Title, before.Updated, 1), (after.Title, after.Updated, after.Sources.Count));
        Assert.True((await Desk.FrontAsync()).Tiles.Single(t => t.Tile.StoryId == before.Id).IsRead);
    }

    [Theory]
    [InlineData(false, "b")]
    [InlineData(true, "")]
    public async Task An_update_that_needs_action_counts_once(bool wasWarned, string shown)
    {
        await Kept("a", needsAction: wasWarned); Go(6); Claude(new Told(null, ["a"])); await Build();
        await Kept("b", needsAction: true); Go(6, days: 1);
        Claude(new Told(1, ["b"], AddsNews: false)); await Build();
        Assert.Equal(shown, Shape((await Editions())[1]));
    }

    [Fact]
    public async Task Claude_sees_what_a_running_story_already_says()
    {
        await Kept("a"); Go(6); Claude(new Told(null, ["a"])); await Build();
        await _world.Store.UpdateAsync<Story>(Documents.Story((await Only()).Tiles[0].StoryId), s => s! with { Summary = new Summary("What is known.", false, "x") });
        await Kept("b"); Go(6, days: 1); await Build();

        var story = JsonDocument.Parse(_world.Claude.CallsTo(Step.Edition)[1].Data).RootElement.GetProperty("stories")[0];
        Assert.Equal(("What is known.", "Title a"), (story.GetProperty("summary").GetString(), story.GetProperty("posts")[0].GetString()));
    }

    [Fact]
    public async Task A_day_without_anything_interesting_has_no_stories_and_is_asked_about_once()
    {
        await Kept("a"); await Kept("b"); Go(6);
        Claude(new Told(null, ["a"], Interest: "low"), new Told(null, ["b"], Interest: "low"));
        await Build();
        await Kept("c"); Go(12); await Build();

        Assert.Equal(("", "a:interest b:interest"), (Shape(await Only()), Out(await Only())));
        Assert.Equal("Because", (await Only()).LeftOut[0].Reason);
        Assert.Single(_world.Claude.CallsTo(Step.Edition));
        Assert.Equal(2, (await Desk.FrontAsync()).LeftOut.Count);
    }

    [Fact]
    public async Task Asked_for_an_edition_without_anything_interesting_is_nothing_new()
    {
        await Kept("a"); Claude(new Told(null, ["a"], Interest: "low"));
        Assert.False(await BuildNow());
    }

    [Fact]
    public async Task What_needs_action_or_was_kept_by_hand_is_shown_however_little_interest_it_has()
    {
        await Kept("advisory", needsAction: true); await LeftOut("mine", "Marketing"); await KeptByReader("mine"); Go(6);
        Claude(new Told(null, ["advisory"], Interest: "low"), new Told(null, ["mine"], Interest: "low"));
        await Build();
        Assert.Equal("advisory | mine", Shape(await Only()));
    }

    // ---- Much is unread. A short page has 12 stories, and 2 of them are always open.

    /// <summary>An edition of a day with this many new stories, all of the same interest.</summary>
    private async Task<Edition> Day(int day, int stories, string interest = "medium")
    {
        var ids = Enumerable.Range(0, stories).Select(i => $"d{day}n{i}").ToArray();
        foreach (var id in ids) await Kept(id);
        Go(6, day);
        _world.Claude.On(Step.Edition, data => new
        {
            stories = data.GetProperty("items").EnumerateArray().OrderBy(i => i.GetProperty("title").GetString(), StringComparer.Ordinal).Select(i => new
            {
                story = (int?)null, items = new[] { i.GetProperty("id").GetInt32() }, title = "S", subtitle = "", topic = "", developing = false, reason = "", interest, addsNews = true,
            }),
        });
        await Build();
        return (await Editions())[^1];
    }

    private Task ShortPage() => _world.Store.TryCreateAsync(Documents.Preferences, new Preferences { HowMuch = HowMuch.Less });

    [Fact]
    public async Task The_more_is_unread_the_fewer_stories_are_added()
    {
        await ShortPage();
        Assert.Equal(8, (await Day(0, 8)).Tiles.Count);
        Assert.Equal(4, (await Day(1, 8)).Tiles.Count); // 12 less 8
        Assert.Empty((await Day(2, 8)).Tiles); // a whole page is unread
        Assert.Equal(2, (await Day(3, 8, "high")).Tiles.Count);
    }

    [Fact]
    public async Task What_is_read_makes_room_again_and_what_was_held_comes_back()
    {
        await ShortPage();
        await Day(0, 12);
        var held = await Day(1, 3);
        Assert.Equal(("", "d1n0:held d1n1:held d1n2:held"), (Shape(held), Out(held)));

        await Desk.MarkReadAsync(_world.Now);
        var next = await Day(2, 1);
        Assert.Equal("d1n0 | d1n1 | d1n2 | d2n0", Shape(next));
        Assert.Empty((await Desk.FrontAsync()).LeftOut);
    }

    [Fact]
    public async Task Opened_stories_are_not_unread()
    {
        await ShortPage();
        foreach (var tile in (await Day(0, 12)).Tiles) await Desk.OpenedAsync(tile.StoryId);
        Assert.Equal(12, (await Day(1, 12)).Tiles.Count);
    }

    [Fact]
    public async Task What_is_held_is_said_once_and_forgotten_after_a_week()
    {
        await ShortPage();
        await Day(0, 12);
        await Day(1, 1);
        Assert.Equal("", Out(await Day(2, 0)));
        await Desk.MarkReadAsync(_world.Now);
        Assert.Equal("d9n0", Shape(await Day(9, 1)));
    }

    [Fact]
    public async Task Beyond_the_length_nothing_is_held_although_much_is_unread()
    {
        await ShortPage();
        await Day(0, 12);
        var edition = await Day(1, 14, "high");
        Assert.Equal((2, 10, 2), (edition.Tiles.Count, edition.LeftOut.Count(i => i.Category == "held"), edition.LeftOut.Count(i => i.Category == "limit")));
    }

    [Fact]
    public async Task Without_an_answer_from_Claude_a_full_page_still_lets_the_first_ones_in()
    {
        await ShortPage();
        await Day(0, 12);
        await Kept("x"); await Kept("y"); await Kept("z"); Go(6, 1);
        _world.Claude.On(Step.Edition, _ => Bad("failed"));
        await Build();
        Assert.Equal(2, (await Editions())[1].Tiles.Count);
    }
}
