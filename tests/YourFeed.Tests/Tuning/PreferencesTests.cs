using System.Text.Json;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Core.Reading;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;
using YourFeed.Tests.Editing;

namespace YourFeed.Tests.Tuning;

/// <summary>What the owner sets, and what that does to screening and editions.</summary>
public sealed class PreferencesTests : IDisposable
{
    private readonly EditingWorld _world = new();
    private readonly PreferencesDesk _desk;

    public PreferencesTests()
    {
        _desk = new PreferencesDesk(_world.Store);
        _world.Store.TryCreateAsync(Documents.People, new PeopleList([new Person("ann", "Ann", "ann")])).Wait();
        _world.Store.TryCreateAsync(Documents.Channels, new ChannelList([
            new Channel("blog", ChannelKind.Feed, "https://ann.example/feed", "Ann's blog") { PersonId = "ann" },
            new Channel("posts", ChannelKind.Bluesky, "https://bsky.app/profile/ann.example", "Ann · Bluesky") { PersonId = "ann" },
            new Channel("other", ChannelKind.Feed, "https://other.example/feed", "Other")])).Wait();
    }

    private Task Kept(string id, string channel = "other", string[]? topics = null, bool needsAction = false, int minutesAgo = 0, string? link = null) =>
        Collected(id, channel, true, topics, needsAction, minutesAgo, link);

    private async Task Collected(string id, string channel, bool keep, string[]? topics = null, bool needsAction = false, int minutesAgo = 0, string? link = null)
    {
        var item = new Item(id, channel, "Title " + id, link ?? "https://x.example/" + id, "", _world.Now.AddMinutes(-minutesAgo), _world.Now);
        await new ItemLog(_world.Store).AppendAsync([item], _world.Now);
        await new VerdictLog(_world.Store).AppendAsync([new Verdict(id, keep, "Said so", topics ?? [], ItemKind.Article, needsAction)], DateOnly.FromDateTime(_world.Now.UtcDateTime));
    }

    private async Task<Edition> Build()
    {
        await new EditionStage(_world.Store, _world.Steps, _world.Clock, new LocalTime("UTC")).RunAsync();
        var names = await _world.Store.ListAsync(Documents.EditionsFolder);
        return names.Count == 0 ? Edition.Empty : (await _world.Store.ReadAsync<Edition>(names[^1]))!.Value;
    }

    private static string Shape(Edition e) => string.Join(" ", e.Tiles.SelectMany(t => t.Items));
    private static string Out(Edition e) => string.Join(" ", e.LeftOut.Select(i => i.ItemId));

    // ---- Boost and Mute

    [Fact]
    public async Task Muting_a_person_mutes_all_their_channels()
    {
        await _desk.SetPersonAsync("ann", Weight.Mute);
        await Kept("a", "blog"); await Kept("b", "posts"); await Kept("c");
        var edition = await Build();
        Assert.Equal(("c", "a b"), (Shape(edition), Out(edition)));
        Assert.All(edition.LeftOut, i => Assert.Equal(("Muted", "muted"), (i.Reason, i.Category)));
    }

    [Theory]
    [InlineData(Weight.Normal)]
    [InlineData(Weight.Boost)]
    public async Task A_channels_setting_wins_over_the_persons(Weight channel)
    {
        await _desk.SetPersonAsync("ann", Weight.Mute);
        await _desk.SetChannelAsync("blog", channel);
        await Kept("a", "blog"); await Kept("b", "posts");
        var edition = await Build();
        Assert.Equal(("a", "b"), (Shape(edition), Out(edition)));
    }

    [Fact]
    public async Task A_muted_item_goes_to_left_out_whatever_the_model_says()
    {
        await _desk.SetChannelAsync("blog", Weight.Mute);
        await Kept("a", "blog", needsAction: true); await Kept("b");
        _world.Claude.On(Step.Edition, _ => (object)new { stories = new[] { new { story = (int?)null, items = new[] { 1, 2 }, title = "All", subtitle = "", topic = "", developing = false, reason = "" } } });
        Assert.Equal("b", Shape(await Build()));
        Assert.DoesNotContain("Title a", _world.Claude.CallsTo(Step.Edition)[0].Data);
    }

    [Fact]
    public async Task An_item_the_reader_kept_is_shown_even_from_a_muted_source()
    {
        await _desk.SetChannelAsync("blog", Weight.Mute);
        await Kept("a", "blog"); await Kept("b");
        await _world.Store.UpdateAsync<ReaderState>(Documents.ReaderState, _ => new ReaderState { Kept = new Dictionary<string, DateTimeOffset> { ["a"] = _world.Now } });
        Assert.Equal("a b", string.Join(" ", (await Build()).Tiles.SelectMany(t => t.Items).Order()));
    }

    [Fact]
    public async Task A_muted_source_is_still_collected_and_screened()
    {
        await _desk.SetChannelAsync("blog", Weight.Mute);
        await _world.Collected("a", channel: "blog");
        _world.Claude.On(Step.Screen, _ => (object)new { keep = true, reason = "Fine", topics = Array.Empty<string>(), kind = "article", needsAction = false });
        await _world.Screen();
        Assert.True((await _world.VerdictOf("a")).Keep);
    }

    [Fact]
    public async Task By_rule_boosted_sources_come_after_coverage_and_before_age()
    {
        await _desk.SetChannelAsync("blog", Weight.Boost);
        await Kept("new"); await Kept("boosted", "blog", minutesAgo: 60);
        await Kept("w1", link: "https://x.example/wide", minutesAgo: 90); await Kept("w2", "posts", link: "https://x.example/wide", minutesAgo: 90);
        Assert.Equal("w1 w2 boosted new", Shape(await Build()));
    }

    [Fact]
    public async Task The_model_is_told_what_is_boosted()
    {
        await _desk.SetPersonAsync("ann", Weight.Boost);
        await Kept("a", "blog"); await Kept("b");
        await Build();
        var items = JsonDocument.Parse(_world.Claude.CallsTo(Step.Edition)[0].Data).RootElement.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("title").GetString()!, i => i.GetProperty("boosted").GetBoolean());
        Assert.Equal((true, false), (items["Title a"], items["Title b"]));
    }

    [Fact]
    public async Task Setting_back_to_normal_removes_the_setting()
    {
        await _desk.SetPersonAsync("ann", Weight.Mute);
        await _desk.SetPersonAsync("ann", null);
        await Kept("a", "blog");
        Assert.Equal("a", Shape(await Build()));
    }

    // ---- Topics

    [Fact]
    public async Task Topics_can_be_added_renamed_weighted_and_removed()
    {
        var id = (await _desk.AddTopicAsync(" AI agents "))!;
        Assert.Null(await _desk.AddTopicAsync("ai AGENTS"));
        Assert.Null(await _desk.AddTopicAsync("  "));
        Assert.True(await _desk.ChangeTopicAsync(id, "Agents", Weight.Boost));
        Assert.Equal(new Topic(id, "Agents") { Weight = Weight.Boost }, Assert.Single((await _desk.TopicsAsync())));
        Assert.True(await _desk.RemoveTopicAsync(id));
        Assert.False(await _desk.RemoveTopicAsync(id));
        Assert.Empty(await _desk.TopicsAsync());
    }

    [Fact]
    public async Task Two_topics_with_names_that_look_alike_get_different_ids()
    {
        var one = await _desk.AddTopicAsync("C#");
        var two = await _desk.AddTopicAsync("C++");
        Assert.NotEqual(one, two);
    }

    [Theory]
    [InlineData(new[] { "dull" }, true)]
    [InlineData(new[] { "dull", "tedious" }, true)]
    [InlineData(new[] { "dull", "plain" }, false)]
    [InlineData(new[] { "dull", "loved" }, false)]
    [InlineData(new string[0], false)]
    public async Task An_item_is_muted_by_topic_only_when_all_its_topics_are(string[] topics, bool muted)
    {
        await Topics();
        await Kept("a", topics: topics); await Kept("b");
        Assert.Equal(muted ? "a" : "", Out(await Build()));
    }

    private Task Topics() => _world.Store.TryCreateAsync(Documents.Topics, new TopicList([
        new Topic("dull", "Dull") { Weight = Weight.Mute }, new Topic("tedious", "Tedious") { Weight = Weight.Mute }, new Topic("plain", "Plain"), new Topic("loved", "Loved") { Weight = Weight.Boost }]));

    [Fact]
    public async Task A_boosted_topic_boosts_its_items()
    {
        await Topics();
        await Kept("new", topics: ["plain"]); await Kept("loved", topics: ["loved", "dull"], minutesAgo: 60);
        Assert.Equal("loved new", Shape(await Build()));
    }

    [Fact]
    public async Task Items_needing_action_ignore_mute_on_topics()
    {
        await Topics();
        await Kept("a", topics: ["dull"], needsAction: true);
        Assert.Equal("a", Shape(await Build()));
    }

    [Theory]
    [InlineData(Weight.Normal, "a")]
    [InlineData(Weight.Boost, "a")]
    public async Task A_sources_setting_wins_over_topics(Weight channel, string shown)
    {
        await Topics();
        await _desk.SetChannelAsync("other", channel);
        await Kept("a", topics: ["dull"]);
        Assert.Equal(shown, Shape(await Build()));
    }

    [Fact]
    public async Task Screening_uses_the_current_topics()
    {
        _world.Claude.On(Step.Screen, _ => (object)new { keep = true, reason = "", topics = new[] { "x" }, kind = "article", needsAction = false });
        var id = (await _desk.AddTopicAsync("Databases"))!;
        await _world.Collected("a"); await _world.Screen();
        Assert.Contains("Databases", _world.Claude.Calls.Last().Instructions);
        await _desk.RemoveTopicAsync(id);
        await _world.Collected("b"); await _world.Screen();
        Assert.DoesNotContain("Databases", _world.Claude.Calls.Last().Instructions);
    }

    [Fact]
    public async Task Starting_topics_are_imported_once_and_change_nothing_that_is_there()
    {
        const string seed = """[{"id":"agents","name":"AI agents","weight":"boost"},{"id":"far","name":"Far away","weight":"mute"}]""";
        Assert.Equal(2, await _desk.ImportTopicsAsync(seed));
        await _desk.ChangeTopicAsync("agents", "Mine", Weight.Normal);
        Assert.Equal(0, await _desk.ImportTopicsAsync(seed));
        Assert.Equal([("Mine", Weight.Normal), ("Far away", Weight.Mute)], (await _desk.TopicsAsync()).Select(t => (t.Name, t.Weight)));
        await Assert.ThrowsAsync<FormatException>(() => _desk.ImportTopicsAsync("{}"));
    }

    // ---- How much

    [Theory]
    [InlineData(HowMuch.Less, "only what clearly matters")]
    [InlineData(HowMuch.More, "generous")]
    public async Task How_much_to_keep_changes_what_screening_is_told(HowMuch much, string words)
    {
        _world.Claude.On(Step.Screen, _ => (object)new { keep = true, reason = "", topics = Array.Empty<string>(), kind = "article", needsAction = false });
        await _world.Collected("a"); await _world.Screen();
        Assert.DoesNotContain(words, _world.Claude.Calls.Last().Instructions);
        await _desk.SetHowMuchAsync(much);
        await _world.Collected("b"); await _world.Screen();
        Assert.Contains(words, _world.Claude.Calls.Last().Instructions);
    }

    [Theory]
    [InlineData(HowMuch.Less, 12)]
    [InlineData(HowMuch.Normal, 25)]
    [InlineData(HowMuch.More, 50)]
    public async Task How_much_to_keep_sets_a_ceiling_and_nothing_is_lost(HowMuch much, int ceiling)
    {
        await _desk.SetHowMuchAsync(much);
        for (var i = 0; i < 60; i++) await Kept($"i{i}", minutesAgo: i);
        var edition = await Build();

        Assert.Equal(ceiling, edition.Tiles.Count);
        Assert.Equal("i0", edition.Tiles[0].Items.Single());
        Assert.Equal(60 - ceiling, edition.LeftOut.Count);
        Assert.All(edition.LeftOut, i => Assert.Equal("limit", i.Category));
    }

    [Fact]
    public async Task What_needs_action_or_was_kept_by_hand_is_never_over_the_ceiling()
    {
        await _desk.SetHowMuchAsync(HowMuch.Less);
        for (var i = 0; i < 30; i++) await Kept($"i{i}", minutesAgo: i);
        await Kept("wanted", minutesAgo: 500);
        for (var i = 0; i < 14; i++) await Kept($"u{i}", needsAction: true, minutesAgo: 600);
        await _world.Store.UpdateAsync<ReaderState>(Documents.ReaderState, _ => new ReaderState { Kept = new Dictionary<string, DateTimeOffset> { ["wanted"] = _world.Now } });
        var edition = await Build();
        Assert.Equal(14, edition.Tiles.Count(t => t.NeedsAction));
        Assert.Contains("wanted", Shape(edition));
        Assert.Equal(45, edition.Tiles.Sum(t => t.Items.Count) + edition.LeftOut.Count);
    }

    [Fact]
    public async Task What_always_stays_takes_its_place_from_the_rest()
    {
        await _desk.SetHowMuchAsync(HowMuch.Less);
        for (var i = 0; i < 20; i++) await Kept($"i{i}", minutesAgo: i);
        for (var i = 0; i < 5; i++) await Kept($"u{i}", needsAction: true);
        Assert.Equal(12, (await Build()).Tiles.Count);
    }

    [Fact]
    public async Task A_story_that_continues_is_never_cut_off()
    {
        _world.Clock.Advance(TimeSpan.FromHours(3));
        await Kept("start", link: "https://x.example/running"); await Build();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        await _desk.SetHowMuchAsync(HowMuch.Less);
        for (var i = 0; i < 20; i++) await Kept($"i{i}", minutesAgo: i);
        await Kept("more", link: "https://x.example/running", minutesAgo: 900);
        // Claude puts the continued story last.
        _world.Claude.On(Step.Edition, data => new
        {
            stories = data.GetProperty("items").EnumerateArray().OrderBy(i => i.GetProperty("title").GetString() == "Title more")
                .Select(i => new { story = i.GetProperty("title").GetString() == "Title more" ? 1 : (int?)null, items = new[] { i.GetProperty("id").GetInt32() }, title = "T", subtitle = "", topic = "", developing = false, reason = "" }),
        });
        Assert.Contains("more", Shape(await Build()));
    }

    [Fact]
    public async Task Over_a_persons_limit_the_highest_ranked_stay()
    {
        await _desk.SetPerPersonAsync(2);
        for (var i = 0; i < 4; i++) await Kept($"a{i}", i % 2 == 0 ? "blog" : "posts", minutesAgo: i);
        for (var i = 0; i < 4; i++) await Kept($"o{i}", minutesAgo: 10 + i);
        var edition = await Build();
        Assert.Equal(("a0 a1 o0 o1 o2 o3", "a2 a3"), (Shape(edition), Out(edition)));
        Assert.All(edition.LeftOut, i => Assert.Equal(("Over the limit for Ann", "limit"), (i.Reason, i.Category)));
    }

    [Fact]
    public async Task The_limit_is_per_day_and_not_per_edition()
    {
        await _desk.SetPerPersonAsync(2);
        _world.Clock.Advance(TimeSpan.FromHours(3)); // 07:00
        await Kept("a", "blog"); Assert.Equal("a", Shape(await Build()));
        await _desk.SetEditionHourAsync(12);
        _world.Clock.Advance(TimeSpan.FromHours(6)); // 13:00
        await Kept("b", "blog"); await Kept("c", "blog", minutesAgo: 5);
        var noon = await Build();
        Assert.Equal(("b", "c"), (Shape(noon), Out(noon)));
        await _desk.SetEditionHourAsync(6);
        _world.Clock.Advance(TimeSpan.FromHours(18)); // 07:00 the next day
        await Kept("d", "blog"); await Kept("e", "blog", minutesAgo: 5);
        Assert.Equal("d e", Shape(await Build()));
    }

    [Fact]
    public async Task A_story_others_also_carry_loses_only_the_item_over_the_limit()
    {
        await _desk.SetPerPersonAsync(1);
        await Kept("first", "blog"); await Kept("x1", "other", link: "https://x.example/x", minutesAgo: 1); await Kept("x2", "posts", link: "https://x.example/x", minutesAgo: 2);
        _world.Claude.On(Step.Edition, data => new { stories = new[] { new { story = (int?)null, items = data.GetProperty("items").EnumerateArray().OrderByDescending(i => i.GetProperty("title").GetString()!.Contains("first")).Select(i => i.GetProperty("id").GetInt32()).Take(1), title = "F", subtitle = "", topic = "", developing = false, reason = "" } } });
        var edition = await Build();
        Assert.Equal(("first x1", "x2"), (Shape(edition), Out(edition)));
    }

    [Fact]
    public async Task Five_a_day_is_the_limit_unless_changed() => Assert.Equal(5, (await _desk.GetAsync()).PerPerson);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000)]
    public async Task A_limit_that_makes_no_sense_is_refused(int limit)
    {
        Assert.False(await _desk.SetPerPersonAsync(limit));
        Assert.Equal(5, (await _desk.GetAsync()).PerPerson);
    }

    // ---- Feedback

    private async Task Story(string id = "s") => await _world.Store.TryCreateAsync(Documents.Story(id),
        new Story(id, "Story " + id, "", "AI", false, [new StorySource("i" + id, "blog", "Ann's blog", "Title", null, "SECRET ARTICLE TEXT", _world.Now, _world.Now, false)]) { Reason = "Two sources carry it" });

    private ReadingDesk Reading => new(_world.Store, _world.Clock, new LocalTime("UTC"));

    private async Task<IReadOnlyList<ReaderEvent>> Events() => await _world.Store.ReadLogAsync<ReaderEvent>(Documents.Events(_world.Now));

    [Theory]
    [InlineData(1, "more")]
    [InlineData(-1, "less")]
    public async Task More_and_less_like_this_are_recorded_and_shown(int value, string kind)
    {
        await Story();
        Assert.True(await Reading.FeedbackAsync("s", value));
        Assert.Equal(value, (await Reading.StoryAsync("s"))!.Feedback);
        Assert.Equal((kind, "s"), ((await Events())[^1].Kind, (await Events())[^1].Subject));
    }

    [Fact]
    public async Task Feedback_can_be_undone_and_changed()
    {
        await Story();
        await Reading.FeedbackAsync("s", 1);
        await Reading.FeedbackAsync("s", -1);
        Assert.Equal(-1, (await Reading.StoryAsync("s"))!.Feedback);
        await Reading.FeedbackAsync("s", 0);
        Assert.Equal(0, (await Reading.StoryAsync("s"))!.Feedback);
    }

    [Theory]
    [InlineData("nothing", 1)]
    [InlineData("s", 2)]
    public async Task Feedback_that_makes_no_sense_is_refused(string id, int value)
    {
        await Story();
        Assert.False(await Reading.FeedbackAsync(id, value));
        Assert.Empty(await Events());
    }

    // ---- Learned

    private LearnStage Learn => new(_world.Store, _world.Steps, _world.Clock);
    private async Task<IReadOnlyList<LearnedSentence>> Sentences() => await new LearnedDesk(_world.Store).SentencesAsync();

    private void Learns(params (string Text, int[] Events)[] sentences) =>
        _world.Claude.On(Step.Learn, _ => (object)new { sentences = sentences.Select(s => new { text = s.Text, events = s.Events }) });

    private async Task Feedback()
    {
        await Story();
        await Reading.FeedbackAsync("s", 1);
    }

    [Fact]
    public async Task Once_a_week_what_the_reader_did_becomes_plain_sentences()
    {
        await Feedback();
        Learns(("Likes posts by Ann.", [1]));
        await Learn.RunAsync();
        Assert.Equal(["Likes posts by Ann."], (await Sentences()).Select(s => s.Text));
        Assert.Equal("claude-haiku-5-5", _world.Claude.CallsTo(Step.Learn).Single().Model);

        _world.Clock.Advance(TimeSpan.FromDays(6));
        await Reading.OpenedAsync("s");
        await Learn.RunAsync();
        Assert.Single(_world.Claude.CallsTo(Step.Learn));
        _world.Clock.Advance(TimeSpan.FromDays(1.1));
        await Learn.RunAsync();
        Assert.Equal(2, _world.Claude.CallsTo(Step.Learn).Count);
    }

    [Fact]
    public async Task Only_what_happened_since_is_sent_with_titles_sources_and_topics_and_never_text()
    {
        await Feedback();
        Learns(("Likes posts by Ann.", [1]));
        await Learn.RunAsync();
        _world.Clock.Advance(TimeSpan.FromDays(8));
        await Reading.SaveAsync("s");
        await Learn.RunAsync();

        var data = JsonDocument.Parse(_world.Claude.CallsTo(Step.Learn)[1].Data).RootElement;
        var e = Assert.Single(data.GetProperty("events").EnumerateArray());
        Assert.Equal(("save", "Story s", "Ann's blog"), (e.GetProperty("did").GetString(), e.GetProperty("title").GetString(), e.GetProperty("sources")[0].GetString()));
        Assert.DoesNotContain("SECRET", _world.Claude.CallsTo(Step.Learn)[1].Data);
    }

    [Fact]
    public async Task Without_anything_new_nothing_is_asked()
    {
        await Learn.RunAsync();
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task Undone_feedback_is_not_learned_from()
    {
        await Feedback();
        await Reading.FeedbackAsync("s", 0);
        await Learn.RunAsync();
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task Sentences_that_rest_on_nothing_known_are_dropped()
    {
        await Feedback();
        Learns(("Rests on nothing.", []), ("Rests on something else.", [7, 0, -1]), ("Rests on an event.", [1, 99]));
        await Learn.RunAsync();
        Assert.Equal(["Rests on an event."], (await Sentences()).Select(s => s.Text));
    }

    [Fact]
    public async Task At_most_fifteen_short_sentences_are_kept()
    {
        await Feedback();
        Learns([.. Enumerable.Range(0, 30).Select(i => ($"Sentence number {i} " + new string('x', 400), new[] { 1 }))]);
        await Learn.RunAsync();
        Assert.Equal(15, (await Sentences()).Count);
        Assert.All(await Sentences(), s => Assert.InRange(s.Text.Length, 1, 160));
    }

    [Fact]
    public async Task A_sentence_the_owner_edited_is_not_changed_again()
    {
        await Feedback();
        Learns(("Likes posts by Ann.", [1]));
        await Learn.RunAsync();
        await new LearnedDesk(_world.Store).EditAsync((await Sentences()).Single().Id, "Likes Ann, but not about sport.");
        _world.Clock.Advance(TimeSpan.FromDays(8));
        await Reading.SaveAsync("s");
        Learns(("Likes posts by Ann.", [1]), ("Saves a lot.", [1]));
        await Learn.RunAsync();
        Assert.Equal(["Likes Ann, but not about sport.", "Saves a lot."], (await Sentences()).Select(s => s.Text));
    }

    [Theory]
    [InlineData("Likes posts by Ann.")]
    [InlineData("likes  posts by ANN")]
    public async Task A_deleted_sentence_does_not_come_back(string again)
    {
        await Feedback();
        Learns(("Likes posts by Ann.", [1]));
        await Learn.RunAsync();
        await new LearnedDesk(_world.Store).DeleteAsync((await Sentences()).Single().Id);
        _world.Clock.Advance(TimeSpan.FromDays(8));
        await Reading.SaveAsync("s");
        Learns((again, [1]));
        await Learn.RunAsync();

        Assert.Empty(await Sentences());
        Assert.Contains("Likes posts by Ann.", _world.Claude.CallsTo(Step.Learn)[1].Data);
    }

    [Fact]
    public async Task A_failure_keeps_what_was_learned_and_the_next_run_tries_again()
    {
        await Feedback();
        _world.Claude.On(Step.Learn, _ => throw new ClaudeFailedException("500"));
        await Learn.RunAsync();
        Learns(("Likes posts by Ann.", [1]));
        await Learn.RunAsync();
        Assert.Single(await Sentences());
    }

    [Fact]
    public async Task Sentences_reach_screening_and_the_edition_as_data_below_the_settings()
    {
        await Feedback();
        Learns(("Likes posts by Ann.", [1]));
        await Learn.RunAsync();
        _world.Claude.On(Step.Screen, _ => (object)new { keep = true, reason = "", topics = Array.Empty<string>(), kind = "article", needsAction = false });
        await _world.Collected("a"); await _world.Screen();
        await Build();

        foreach (var step in new[] { Step.Screen, Step.Edition })
        {
            var call = _world.Claude.CallsTo(step)[0];
            Assert.Contains("Likes posts by Ann.", call.Data);
            Assert.DoesNotContain("Likes posts by Ann.", call.Instructions);
        }
    }

    [Fact]
    public async Task Explicit_settings_win_over_anything_learned()
    {
        await Feedback();
        Learns(("Loves everything from Other.", [1]));
        await Learn.RunAsync();
        await _desk.SetChannelAsync("other", Weight.Mute);
        await Kept("a"); await Kept("b", "blog");
        Assert.Equal("b", Shape(await Build()));
    }

    // ---- Why it's here

    [Fact]
    public async Task The_story_says_why_it_is_where_it_is()
    {
        await Story();
        await _desk.SetPersonAsync("ann", Weight.Boost);
        var why = (await Reading.StoryAsync("s"))!.Why;
        Assert.Equal("Two sources carry it", why.Reason);
        Assert.Equal(["Ann's blog: Boost, set for Ann"], why.Weights);
    }

    [Fact]
    public async Task A_weight_that_was_set_to_normal_is_not_mentioned_either()
    {
        await Story();
        await _desk.SetChannelAsync("blog", Weight.Normal);
        Assert.Empty((await Reading.StoryAsync("s"))!.Why.Weights);
    }

    [Fact]
    public async Task Weights_that_are_normal_are_not_mentioned()
    {
        await Story();
        Assert.Empty((await Reading.StoryAsync("s"))!.Why.Weights);
    }

    [Fact]
    public async Task A_channels_own_setting_is_the_one_that_is_named()
    {
        await Story();
        await _desk.SetPersonAsync("ann", Weight.Boost);
        await _desk.SetChannelAsync("blog", Weight.Mute);
        Assert.Equal(["Ann's blog: Mute, set for this source"], (await Reading.StoryAsync("s"))!.Why.Weights);
    }

    public void Dispose() => _world.Dispose();
}
