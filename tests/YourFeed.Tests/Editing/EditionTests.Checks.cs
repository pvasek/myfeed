using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Editing;
using YourFeed.Storage;
using YourFeed.Tests.Collecting;

namespace YourFeed.Tests.Editing;

/// <summary>Whatever the model answers and whatever breaks, an edition is complete.</summary>
public sealed partial class EditionTests
{
    private static List<string> AllItems(Edition edition) => [.. edition.Tiles.SelectMany(t => t.Items).Order()];

    private async Task ThreeKept()
    {
        await Kept("a"); await Kept("b"); await Kept("c");
        Go(6);
    }

    [Fact]
    public async Task An_item_the_model_leaves_out_becomes_a_story_of_its_own_at_the_end()
    {
        await ThreeKept();
        Claude(new Told(null, ["c"]));
        await Build();

        var edition = await Only();
        Assert.Equal("c", edition.Tiles[0].Items.Single());
        Assert.Equal(["a", "b", "c"], AllItems(edition));
        Assert.Equal("Title a", edition.Tiles.Single(t => t.Items.Contains("a")).Title);
    }

    [Fact]
    public async Task An_item_in_two_stories_stays_in_the_first()
    {
        await ThreeKept();
        Claude(new Told(null, ["a", "b"]), new Told(null, ["b", "c"]));
        await Build();
        Assert.Equal("a+b | c", Shape(await Only()));
    }

    [Fact]
    public async Task An_item_twice_in_one_story_is_there_once()
    {
        await ThreeKept();
        Claude(new Told(null, ["a", "a", "b", "c"]));
        await Build();
        Assert.Equal("a+b+c", Shape(await Only()));
    }

    [Fact]
    public async Task Unknown_items_and_empty_stories_are_dropped()
    {
        await ThreeKept();
        Claude(new Told(null, ["nothing"]), new Told(null, ["a", "nothing", "b", "c"]), new Told(null, []));
        await Build();
        Assert.Equal("a+b+c", Shape(await Only()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(99)]
    public async Task An_unknown_story_number_means_a_new_story(int number)
    {
        await ThreeKept();
        Claude(new Told(number, ["a", "b", "c"]));
        await Build();
        Assert.Equal("a+b+c", Shape(await Only()));
        Assert.False((await Only()).Tiles.Single().Updated);
    }

    [Fact]
    public async Task An_existing_story_named_twice_is_one_story()
    {
        await Kept("a"); Go(6); Claude(new Told(null, ["a"])); await Build();
        await Kept("b"); await Kept("c"); Go(6, days: 1);
        Claude(new Told(1, ["b"], "First"), new Told(1, ["c"], "Second"));
        await Build();

        var tile = Assert.Single((await Editions())[1].Tiles);
        Assert.Equal(("First", 3), (tile.Title, tile.Posts));
        Assert.Equal(["b", "c"], tile.Items);
    }

    [Fact]
    public async Task Existing_stories_are_never_merged_or_split()
    {
        await Kept("a"); await Kept("b"); Go(6);
        Claude(new Told(null, ["a"], "A"), new Told(null, ["b"], "B"));
        await Build();
        var before = (await Editions())[0].Tiles.ToDictionary(t => t.Title, t => t.StoryId);
        await Kept("c"); Go(6, days: 1);
        Claude(new Told(1, ["c"], "Everything is one"));
        await Build();

        async Task<string> SourcesOf(string title) => string.Join("+", (await _world.Store.ReadAsync<Story>(Documents.Story(before[title])))!.Value.Sources.Select(s => s.ItemId));
        Assert.Equal(("a+c", "b"), (await SourcesOf("A"), await SourcesOf("B")));
    }

    [Fact]
    public async Task Texts_are_shortened_and_an_empty_title_is_replaced()
    {
        await ThreeKept();
        _world.Claude.On(Step.Edition, _ => _world.Claude.Reply(new
        {
            stories = new[]
            {
                new { story = (int?)null, items = new[] { 1 }, title = "  ", subtitle = new string('s', 900), topic = new string('t', 900), developing = false, reason = new string('r', 900) },
                new { story = (int?)null, items = new[] { 2, 3 }, title = "Generics like List<T> \u0007in C#", subtitle = "", topic = "", developing = false, reason = "" },
            },
        }));
        await Build();

        var tiles = (await Only()).Tiles;
        Assert.StartsWith("Title ", tiles[0].Title);
        Assert.InRange(tiles[0].Subtitle.Length, 1, 200);
        Assert.InRange(tiles[0].Topic.Length, 1, 40);
        Assert.InRange(tiles[0].Reason.Length, 1, 140);
        Assert.Equal("Generics like List<T> in C#", tiles[1].Title);
    }

    public static TheoryData<string> Unusable => ["malformed", "refused", "cut off", "failed", "nothing placed"];

    private ClaudeReply Bad(string kind) => kind switch
    {
        "malformed" => _world.Claude.Raw("{"),
        "refused" => _world.Claude.Raw("", ClaudeStop.Refused),
        "cut off" => _world.Claude.Raw("{\"stories\":[", ClaudeStop.CutOff),
        "failed" => throw new ClaudeFailedException("500"),
        _ => _world.Claude.Reply(new { stories = Array.Empty<object>() }),
    };

    [Theory, MemberData(nameof(Unusable))]
    public async Task After_one_unusable_answer_Claude_is_asked_again(string kind)
    {
        await ThreeKept();
        _world.Claude.On(Step.Edition, _ => Bad(kind), call => _world.Claude.Reply(Answer(call, [new Told(null, ["c", "a"], "Second try"), new Told(null, ["b"])])));
        await Build();
        Assert.Equal("Second try", (await Only()).Tiles[0].Title);
    }

    [Theory, MemberData(nameof(Unusable))]
    public async Task After_two_unusable_answers_the_edition_is_built_by_rule(string kind)
    {
        await ThreeKept();
        _world.Claude.On(Step.Edition, _ => Bad(kind));
        await Build();

        Assert.Equal(["a", "b", "c"], AllItems(await Only()));
        Assert.Equal(3, (await Only()).Tiles.Count);
        Assert.Equal(2, _world.Claude.CallsTo(Step.Edition).Count);
    }

    [Fact]
    public async Task At_the_spending_limit_the_edition_is_built_by_rule_without_asking()
    {
        await _world.Store.TryCreateAsync(Documents.Settings, new Settings { MonthlyLimit = 0 });
        await ThreeKept();
        await Build();

        Assert.Equal(["a", "b", "c"], AllItems(await Only()));
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task By_rule_wider_coverage_comes_first_and_then_the_newest()
    {
        await Kept("old"); _world.Clock.Advance(TimeSpan.FromMinutes(5));
        await Kept("wide", link: "https://example.com/w"); await Kept("wide2", link: "https://example.com/w", channel: "d");
        await Kept("same", link: "https://example.com/s"); await Kept("same2", link: "https://example.com/s");
        _world.Clock.Advance(TimeSpan.FromMinutes(5));
        await Kept("new");
        Go(6);
        _world.Claude.On(Step.Edition, _ => Bad("failed"));
        await Build();

        Assert.Equal("wide+wide2 | new | same+same2 | old", Shape(await Only()));
    }

    [Theory]
    [InlineData("stories/")]
    [InlineData("editions/")]
    [InlineData("index/placed")]
    [InlineData("index/links")]
    public async Task A_run_that_dies_while_writing_is_continued_without_asking_again(string crashOn)
    {
        await ThreeKept();
        Claude(new Told(null, ["b", "a"], "Together"), new Told(null, ["c"]));
        var real = _world.Store;
        _world.Store = new CrashingStore(real) { CrashOn = crashOn };
        await Assert.ThrowsAsync<CrashException>(Build);
        _world.Store = real;
        Claude(new Told(null, ["a", "b", "c"], "Something else"));

        await Build();

        Assert.Single(_world.Claude.CallsTo(Step.Edition));
        Assert.Equal("a+b | c", Shape(await Only()).Replace("b+a", "a+b"));
        Assert.Equal(2, (await _world.Store.ListAsync("stories/")).Count);

        // And nothing is placed a second time later.
        Go(6, days: 1);
        await Build();
        Assert.Single(await Editions());
    }

    [Fact]
    public async Task A_run_that_dies_is_continued_even_when_the_next_slot_has_come()
    {
        await ThreeKept();
        Claude(new Told(null, ["a", "b", "c"], "Morning"));
        var real = _world.Store;
        _world.Store = new CrashingStore(real) { CrashOn = "editions/" };
        await Assert.ThrowsAsync<CrashException>(Build);
        _world.Store = real;
        await Kept("d"); Go(6, days: 1);
        Claude(new Told(null, ["d"], "Noon"));

        await Build();

        Assert.Equal(["Morning", "Noon"], (await Editions()).Select(e => e.Tiles.Single().Title));
    }

    [Fact]
    public async Task Building_again_for_the_same_slot_changes_nothing()
    {
        await ThreeKept();
        Claude(new Told(null, ["a", "b", "c"]));
        await Build();
        var before = await _world.Store.ListAsync("");
        await Build();
        await Build();

        Assert.Equal(before, await _world.Store.ListAsync(""));
        Assert.Single(_world.Claude.CallsTo(Step.Edition));
    }

    [Fact]
    public async Task With_very_many_items_only_some_are_shown_to_Claude_and_none_is_lost()
    {
        for (var i = 0; i < 210; i++) await Kept($"i{i}");
        Go(6);
        Claude(new Told(null, ["i209"]));
        await Build();

        Assert.Equal(210, AllItems(await Only()).Concat((await Only()).LeftOut.Select(i => i.ItemId)).Distinct().Count());
        var shown = System.Text.Json.JsonDocument.Parse(_world.Claude.CallsTo(Step.Edition)[0].Data).RootElement.GetProperty("items").GetArrayLength();
        Assert.Equal(150, shown);
    }

    [Fact]
    public async Task Items_needing_action_come_first_whatever_the_model_says()
    {
        await Kept("a"); await Kept("advisory", needsAction: true); await Kept("b"); await Kept("advisory2", needsAction: true);
        Go(6);
        Claude(new Told(null, ["a"]), new Told(null, ["advisory2"]), new Told(null, ["b"]), new Told(null, ["advisory"]));
        await Build();

        var edition = await Only();
        Assert.Equal("advisory2 | advisory | a | b", Shape(edition));
        Assert.Equal([true, true, false, false], edition.Tiles.Select(t => t.NeedsAction));
    }

    [Fact]
    public async Task By_rule_too_items_needing_action_come_first()
    {
        await Kept("a"); await Kept("advisory", needsAction: true); await Kept("b");
        Go(6);
        _world.Claude.On(Step.Edition, _ => Bad("failed"));
        await Build();
        Assert.Equal("advisory", (await Only()).Tiles[0].Items.Single());
    }

    [Fact]
    public async Task A_story_that_is_continued_keeps_its_summary_until_there_is_a_new_one()
    {
        await Kept("a"); Go(6); Claude(new Told(null, ["a"])); await Build();
        var id = (await Only()).Tiles[0].StoryId;
        await _world.Store.UpdateAsync<Story>(Documents.Story(id), s => s! with { Summary = new Summary("The summary.", false, "x") });
        await Kept("b"); Go(6, days: 1); Claude(new Told(1, ["b"])); await Build();

        Assert.Equal("The summary.", (await _world.Store.ReadAsync<Story>(Documents.Story(id)))!.Value.Summary!.Text);
    }

    [Fact]
    public async Task An_item_already_in_a_story_is_never_there_twice()
    {
        await Kept("a"); Go(6); Claude(new Told(null, ["a"])); await Build();
        await _world.Store.UpdateAsync<PlacedItems>(Documents.Placed, _ => PlacedItems.Empty); // lost
        Go(6, days: 1); Claude(new Told(1, ["a"])); await Build();

        Assert.Equal(1, (await Editions())[1].Tiles.Single().Posts);
    }
}
