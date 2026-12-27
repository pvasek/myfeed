using YourFeed.Channels.Sources;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Collecting;
using YourFeed.Core.Editing;
using YourFeed.Core.Sources;
using YourFeed.Core.Tuning;
using YourFeed.Storage;
using YourFeed.Tests.Collecting;
using YourFeed.Tests.Editing;

namespace YourFeed.Tests.Tuning;

/// <summary>Counts, health groups, archiving, new addresses, the monthly recheck, and spending settings.</summary>
public sealed class HealthTests : IDisposable
{
    private readonly EditingWorld _world = new();
    private readonly FakeWeb _web = new();

    private static Channel Feed(string id, ChannelState state = ChannelState.Active, string? person = null, string? address = null) =>
        new(id, ChannelKind.Feed, address ?? $"https://{id}.example/feed", "Channel " + id) { State = state, PersonId = person };

    private Task Channels(params Channel[] channels) => _world.Store.UpdateAsync<ChannelList>(Documents.Channels, _ => new ChannelList(channels));

    private Task Health(params (string Id, ChannelHealth Health)[] health) =>
        _world.Store.UpdateAsync<HealthList>(Documents.Health, _ => new HealthList(health.ToDictionary(h => h.Id, h => h.Health)));

    private async Task<IReadOnlyList<Channel>> Stored() => (await _world.Store.ReadAsync<ChannelList>(Documents.Channels))!.Value.Channels;

    private async Task<Dictionary<string, ChannelState>> States() => (await Stored()).ToDictionary(c => c.Id, c => c.State);

    // ---- Counts

    private async Task Item(string id, string channel, bool? keep, int daysAgo = 0)
    {
        var at = _world.Now.AddDays(-daysAgo);
        await new ItemLog(_world.Store).AppendAsync([new Item(id, channel, "T", null, "", at, at)], at);
        if (keep is { } k) await new VerdictLog(_world.Store).AppendAsync([new Verdict(id, k, "", [], ItemKind.Article, false)], DateOnly.FromDateTime(at.UtcDateTime));
    }

    private async Task<SourceCounts> Counted()
    {
        await new CountStage(_world.Store, _world.Clock).RunAsync();
        return (await _world.Store.ReadAsync<SourceCounts>(Documents.Counts))!.Value;
    }

    [Fact]
    public async Task Received_and_kept_items_of_sixty_days_are_counted_by_channel()
    {
        await Item("a", "x", true); await Item("b", "x", false, 30); await Item("c", "x", null, 59); await Item("old", "x", true, 61); await Item("d", "y", true);
        var counts = await Counted();
        Assert.Equal((new SourceCount(3, 1), new SourceCount(1, 1)), (counts.Of("x"), counts.Of("y")));
        Assert.Equal(new SourceCount(0, 0), counts.Of("nothing"));
    }

    [Fact]
    public async Task They_are_counted_once_a_day()
    {
        await Item("a", "x", true);
        await Counted();
        await Item("b", "x", true);
        Assert.Equal(1, (await Counted()).Of("x").Received);
        _world.Clock.Advance(TimeSpan.FromHours(24));
        Assert.Equal(2, (await Counted()).Of("x").Received);
    }

    [Theory]
    [InlineData(20, 1, Weight.Mute)]
    [InlineData(20, 2, Weight.Mute)]
    [InlineData(20, 3, null)]
    [InlineData(9, 0, null)]
    [InlineData(10, 9, Weight.Boost)]
    [InlineData(10, 8, null)]
    [InlineData(4, 4, null)]
    [InlineData(5, 5, Weight.Boost)]
    public void Mute_and_boost_are_suggested_from_the_counts(int received, int kept, Weight? suggested) =>
        Assert.Equal(suggested, new SourceCount(received, kept).Suggested);

    // ---- Health groups

    private HealthGroup GroupOf(ChannelHealth health) => ChannelHealthGroups.Of(health, _world.Now);

    private ChannelHealth Newest(int daysAgo) => new() { NewestEntry = _world.Now.AddDays(-daysAgo), LastSuccess = _world.Now };

    [Theory]
    [InlineData(1, HealthGroup.Recent)]
    [InlineData(29, HealthGroup.Recent)]
    [InlineData(31, HealthGroup.ThisYear)]
    [InlineData(364, HealthGroup.ThisYear)]
    [InlineData(366, HealthGroup.Quiet)]
    [InlineData(3 * 365 - 1, HealthGroup.Quiet)]
    [InlineData(3 * 365 + 2, HealthGroup.Silent)]
    public void A_channel_that_can_be_read_is_grouped_by_its_newest_entry(int daysAgo, HealthGroup group) => Assert.Equal(group, GroupOf(Newest(daysAgo)));

    [Theory]
    [InlineData("The page was not found (404).", HealthGroup.Broken)]
    [InlineData("The site's name does not exist.", HealthGroup.Broken)]
    [InlineData("The site took too long to answer.", HealthGroup.Broken)]
    [InlineData("The answer is not a feed.", HealthGroup.Unreadable)]
    [InlineData("The site refused the request (403).", HealthGroup.Unreadable)]
    public void A_channel_that_keeps_failing_is_broken_or_unreadable(string error, HealthGroup group) =>
        Assert.Equal(group, GroupOf(new ChannelHealth { Failures = 5, LastError = error, NewestEntry = _world.Now.AddDays(-2) }));

    [Fact]
    public void A_few_failures_do_not_make_a_channel_broken() =>
        Assert.Equal(HealthGroup.Recent, GroupOf(Newest(1) with { Failures = 4, LastError = "The page was not found (404)." }));

    [Fact]
    public void A_channel_that_was_never_read_is_unknown() => Assert.Equal(HealthGroup.Unknown, GroupOf(new ChannelHealth()));

    [Fact]
    public void A_channel_without_any_dates_is_unknown() => Assert.Equal(HealthGroup.Unknown, GroupOf(new ChannelHealth { LastSuccess = _world.Now }));

    [Theory]
    [InlineData(1, 10, false)]   // daily, ten days of silence
    [InlineData(1, 31, true)]    // daily, a month of silence
    [InlineData(20, 31, false)]  // every three weeks
    [InlineData(20, 119, false)]
    [InlineData(20, 121, true)]
    [InlineData(null, 400, false)]
    public void Silence_much_longer_than_usual_is_flagged(int? usual, int silence, bool flagged) =>
        Assert.Equal(flagged, ChannelHealthGroups.IsUnusuallySilent(Newest(silence) with { UsualDays = usual }, _world.Now));

    [Fact]
    public async Task The_usual_time_between_entries_is_learned_when_a_channel_is_read()
    {
        using var world = new CollectingWorld();
        var channel = await world.Follow("https://example.com/feed");
        world.Web.Serve("https://example.com/feed", Feeds.Rss(("1", "a", "Fri, 27 Nov 2026 10:00:00 GMT"), ("2", "b", "Wed, 25 Nov 2026 10:00:00 GMT"), ("3", "c", "Mon, 23 Nov 2026 10:00:00 GMT"), ("4", "d", "Sun, 01 Nov 2026 10:00:00 GMT")));
        await world.Collect();
        Assert.Equal(2, (await world.Store.ReadAsync<HealthList>(Documents.Health))!.Value.Of(channel.Id).UsualDays);
    }

    // ---- Archiving

    private ArchiveDesk Archive => new(_world.Store, _world.Clock);

    private async Task Mixed()
    {
        await Channels(Feed("recent"), Feed("quiet"), Feed("silent"), Feed("broken"), Feed("unreadable"), Feed("dormant", ChannelState.Dormant), Feed("unknown"));
        await Health(("recent", Newest(1)), ("quiet", Newest(500)), ("silent", Newest(2000)), ("broken", new ChannelHealth { Failures = 9, LastError = "The page is gone (410)." }),
            ("unreadable", new ChannelHealth { Failures = 9, LastError = "The answer is not a feed." }), ("dormant", Newest(2000)));
    }

    [Fact]
    public async Task All_silent_and_broken_channels_are_archived_in_one_step()
    {
        await Mixed();
        Assert.Equal(2, await Archive.ArchiveDeadAsync());
        Assert.Equal(["broken", "silent"], (await States()).Where(s => s.Value == ChannelState.Archived).Select(s => s.Key).Order());
    }

    [Fact]
    public async Task Undo_restores_exactly_those()
    {
        await Mixed();
        await Archive.ArchiveAsync("quiet");
        await Archive.ArchiveDeadAsync();
        Assert.Equal(2, await Archive.UndoAsync());
        Assert.Equal(["quiet"], (await States()).Where(s => s.Value == ChannelState.Archived).Select(s => s.Key));
        Assert.Equal(0, await Archive.UndoAsync());
    }

    [Fact]
    public async Task The_same_ones_can_be_removed_instead_and_brought_back()
    {
        await Mixed();
        await new SourcesDesk(_world.Store, _world.Clock).RemoveAsync("quiet");
        Assert.Equal(2, await Archive.RemoveDeadAsync());
        Assert.Equal(["broken", "quiet", "silent"], (await States()).Where(s => s.Value == ChannelState.Removed).Select(s => s.Key).Order());
        Assert.Equal(ChannelState.Removed, await Archive.CanUndoAsync());

        Assert.Equal(2, await Archive.UndoAsync());
        Assert.Equal(["quiet"], (await States()).Where(s => s.Value == ChannelState.Removed).Select(s => s.Key));
        Assert.Null(await Archive.CanUndoAsync());
    }

    [Fact]
    public async Task Undo_leaves_alone_what_was_changed_since()
    {
        await Mixed();
        await Archive.ArchiveDeadAsync();
        await new SourcesDesk(_world.Store, _world.Clock).RemoveAsync("broken");
        Assert.Equal(1, await Archive.UndoAsync());
        Assert.Equal((ChannelState.Removed, ChannelState.Active), ((await States())["broken"], (await States())["silent"]));
    }

    [Fact]
    public async Task An_archived_channel_is_not_read_and_can_be_restored()
    {
        await Channels(Feed("a"));
        _web.Serve("https://a.example/feed", Feeds.Rss());
        Task Collect() => new CollectionRun(_world.Store, [new YourFeed.Channels.FeedReader(_web)], _world.Clock).RunAsync();
        await Archive.ArchiveAsync("a");
        await Collect();
        Assert.Empty(_web.Requests);
        Assert.True(await Archive.RestoreAsync("a"));
        await Collect();
        Assert.Single(_web.Requests);
        Assert.False(await Archive.RestoreAsync("a"));
        Assert.False(await Archive.ArchiveAsync("nothing"));
    }

    [Fact]
    public async Task A_restored_channel_is_tried_at_once()
    {
        await Channels(Feed("a"));
        await Health(("a", new ChannelHealth { Failures = 9, LastError = "x", NotBefore = _world.Now.AddDays(1) }));
        await Archive.ArchiveAsync("a");
        await Archive.RestoreAsync("a");
        Assert.Null((await _world.Store.ReadAsync<HealthList>(Documents.Health))!.Value.Of("a").NotBefore);
    }

    // ---- New addresses

    private NewAddressStage Moves => new(_web, _world.Store, _world.Clock);
    private SuggestionDesk Suggestions => new(_world.Store, _world.Clock);

    private static string Rss(string title, params string[] posts) =>
        Feeds.Rss([.. posts.Select((p, i) => (i.ToString(), p, "Fri, 27 Nov 2026 10:00:00 GMT"))]).Replace("<title>Example</title>", $"<title>{title}</title>");

    private async Task Broken(string id = "a", params string[] collected)
    {
        await Channels(Feed(id));
        await Health((id, new ChannelHealth { Failures = 9, LastError = "The page was not found (404)." }));
        foreach (var title in collected)
            await new ItemLog(_world.Store).AppendAsync([new Item(Hash.Of(title), id, title, null, "", _world.Now.AddDays(-40), _world.Now.AddDays(-40))], _world.Now.AddDays(-40));
    }

    [Fact]
    public async Task A_new_feed_on_the_sites_home_page_is_suggested_with_evidence()
    {
        await Broken("a", "A post that was collected before");
        _web.Serve("https://a.example/", "<link rel=alternate type='application/rss+xml' href='/new.xml'>", "text/html").Serve("https://a.example/new.xml", Rss("Whatever", "A post that was collected before", "A newer one"));
        await Moves.RunAsync();

        var s = Assert.Single(await Suggestions.WaitingAsync());
        Assert.Equal(("https://a.example/new.xml", "a", true), (s.Address, s.Replaces, s.IsStrong));
        Assert.Contains("1 post", s.Evidence);
    }

    [Theory]
    [InlineData("Channel a", true)]
    [InlineData("channel A", true)]
    [InlineData("Buy cheap things here", false)]
    public async Task Without_posts_in_common_the_title_tells(string title, bool strong)
    {
        await Broken();
        _web.Serve("https://a.example/", "<link rel=alternate type='application/rss+xml' href='/new.xml'>", "text/html").Serve("https://a.example/new.xml", Rss(title, "Something"));
        await Moves.RunAsync();
        Assert.Equal(strong, Assert.Single(await Suggestions.WaitingAsync()).IsStrong);
    }

    [Fact]
    public async Task A_permanent_move_that_was_seen_while_reading_is_suggested()
    {
        using var world = new CollectingWorld();
        var channel = await world.Follow("https://old.example/feed", "The blog");
        world.Web.Serve("https://old.example/feed", r => new YourFeed.Core.Fetching.SourceResponse(System.Net.HttpStatusCode.OK, System.Text.Encoding.UTF8.GetBytes(Rss("The blog", "One")), null, new Uri("https://new.example/feed"), MovedTo: new Uri("https://new.example/feed")));
        world.Web.Serve("https://new.example/feed", Rss("The blog", "One"));
        await world.Collect();
        await new NewAddressStage(world.Web, world.Store, world.Clock).RunAsync();

        var s = Assert.Single(await new SuggestionDesk(world.Store, world.Clock).WaitingAsync());
        Assert.Equal(("https://new.example/feed", channel.Id), (s.Address, s.Replaces));
    }

    [Fact]
    public async Task Nothing_changes_without_confirmation_and_confirming_changes_the_address_only()
    {
        await Broken();
        _web.Serve("https://a.example/", "<link rel=alternate type='application/rss+xml' href='/new.xml'>", "text/html").Serve("https://a.example/new.xml", Rss("Channel a", "Something"));
        await Moves.RunAsync();
        Assert.Equal("https://a.example/feed", (await Stored()).Single().Address);

        await Suggestions.ConfirmAsync((await Suggestions.WaitingAsync()).Single().Id);
        var channel = (await Stored()).Single();
        Assert.Equal(("a", "https://a.example/new.xml", "Channel a", ChannelState.Active), (channel.Id, channel.Address, channel.Title, channel.State));
        Assert.Equal((0, null), ((await _world.Store.ReadAsync<HealthList>(Documents.Health))!.Value.Of("a").Failures, (await _world.Store.ReadAsync<HealthList>(Documents.Health))!.Value.Of("a").NotBefore));
    }

    [Fact]
    public async Task A_moved_channel_is_recognised_under_its_new_address()
    {
        await Channels(Feed("a", address: "https://a.example/new.xml"));
        Assert.False(await new SourcesDesk(_world.Store, _world.Clock).AddAsync(new NewChannel(ChannelKind.Feed, "https://a.example/new.xml", "x")));
    }

    [Fact]
    public async Task A_rejected_address_is_not_suggested_again()
    {
        await Broken();
        _web.Serve("https://a.example/", "<link rel=alternate type='application/rss+xml' href='/new.xml'>", "text/html").Serve("https://a.example/new.xml", Rss("x", "Something"));
        await Moves.RunAsync();
        await Suggestions.RejectAsync((await Suggestions.WaitingAsync()).Single().Id);
        _world.Clock.Advance(TimeSpan.FromDays(60));
        await Moves.RunAsync();
        Assert.Empty(await Suggestions.WaitingAsync());
    }

    [Fact]
    public async Task A_broken_channel_is_looked_for_once_a_month_and_a_few_in_every_run()
    {
        await Channels([.. Enumerable.Range(0, 12).Select(i => Feed("c" + i))]);
        await Health([.. Enumerable.Range(0, 12).Select(i => ("c" + i, new ChannelHealth { Failures = 9, LastError = "The page was not found (404)." }))]);
        await Moves.RunAsync();
        Assert.Equal(5, _web.Requests.Select(r => r.Address.Host).Distinct().Count());
        await Moves.RunAsync(); await Moves.RunAsync(); await Moves.RunAsync();
        Assert.Equal(12, _web.Requests.Select(r => r.Address.Host).Distinct().Count());
        var before = _web.Requests.Count;
        await Moves.RunAsync();
        Assert.Equal(before, _web.Requests.Count);
        _world.Clock.Advance(TimeSpan.FromDays(31));
        await Moves.RunAsync();
        Assert.True(_web.Requests.Count > before);
    }

    [Fact]
    public async Task The_same_broken_address_is_not_suggested_as_the_new_one()
    {
        await Broken();
        _web.Serve("https://a.example/", "<link rel=alternate type='application/rss+xml' href='/feed'>", "text/html").Serve("https://a.example/feed", Rss("Channel a", "x"));
        await Moves.RunAsync();
        Assert.Empty(await Suggestions.WaitingAsync());
    }

    // ---- Monthly recheck

    private RecheckStage Recheck => new(_web, _world.Store, new Resolver(_web, _world.Store, _world.Steps, ["social.example"]), Suggestions, _world.Clock, hasXToken: true);

    private Task People(params string[] handles) => _world.Store.UpdateAsync<PeopleList>(Documents.People, _ => new PeopleList([.. handles.Select(h => new Person(Person.IdFor(h), h, h))]));

    private void BlueskyAccount(string handle, string lastPost)
    {
        _web.Serve($"https://public.api.bsky.app/xrpc/app.bsky.actor.getProfile?actor={handle}", $"{{\"handle\":\"{handle}\"}}", "application/json");
        _web.Serve($"https://public.api.bsky.app/xrpc/app.bsky.feed.getAuthorFeed?actor={handle}&limit=50&filter=posts_and_author_threads",
            $"{{\"feed\":[{{\"post\":{{\"uri\":\"at://did:x/app.bsky.feed.post/1\",\"author\":{{\"did\":\"did:x\",\"handle\":\"{handle}\"}},\"record\":{{\"text\":\"Hi.\",\"createdAt\":\"{lastPost}\"}}}}}}]}}", "application/json");
    }

    [Fact]
    public async Task People_who_are_not_covered_are_looked_for_again()
    {
        await People("someone");
        BlueskyAccount("someone.bsky.social", "2026-11-20T10:00:00Z");
        await Recheck.RunAsync();
        Assert.Equal("https://bsky.app/profile/someone.bsky.social", Assert.Single(await Suggestions.WaitingAsync()).Address);
    }

    [Fact]
    public async Task People_who_are_covered_are_not()
    {
        await People("someone");
        await Channels(Feed("a", person: Person.IdFor("someone")));
        await Recheck.RunAsync();
        Assert.Empty(_web.Requests);
    }

    [Fact]
    public async Task It_does_not_ask_Claude()
    {
        await People("someone");
        await Recheck.RunAsync();
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task Each_is_looked_for_once_a_month_and_the_work_is_spread()
    {
        var handles = Enumerable.Range(0, 720).Select(i => "h" + i).ToArray();
        await People(handles);
        await Recheck.RunAsync();
        Assert.Equal(2, Asked());
        for (var i = 0; i < 359; i++) await Recheck.RunAsync();
        Assert.Equal(720, Asked());
        await Recheck.RunAsync();
        Assert.Equal(720, Asked());

        _world.Clock.Advance(TimeSpan.FromDays(31));
        _web.Requests.Clear();
        await Recheck.RunAsync();
        Assert.Equal(2, Asked());

        int Asked() => _web.Requests.Select(r => r.Address.ToString()).Where(a => a.Contains("searchActors")).Distinct().Count();
    }

    [Fact]
    public async Task Rejected_matches_are_not_suggested()
    {
        await People("someone");
        await _world.Store.TryCreateAsync(Documents.Rejections, new Rejections([new Rejections.Match("someone", ChannelKind.Bluesky, "")]));
        BlueskyAccount("someone.bsky.social", "2026-11-20T10:00:00Z");
        await Recheck.RunAsync();
        Assert.Empty(await Suggestions.WaitingAsync());
    }

    [Theory]
    [InlineData("2026-11-20T10:00:00Z", ChannelState.Active)]
    [InlineData("2023-11-20T10:00:00Z", ChannelState.Dormant)]
    public async Task An_account_that_had_been_put_aside_comes_back_by_itself_when_it_posts_again(string lastPost, ChannelState state)
    {
        await People("someone");
        var dormant = new Channel("d", ChannelKind.Bluesky, "https://bsky.app/profile/elsewhere.example", "Someone · Bluesky") { State = ChannelState.Dormant, PersonId = Person.IdFor("someone") };
        await Channels(dormant, Feed("a", person: Person.IdFor("someone")));
        BlueskyAccount("elsewhere.example", lastPost);
        await Recheck.RunAsync();

        Assert.Equal(state, (await States())["d"]);
        Assert.Empty(await Suggestions.WaitingAsync());
    }

    private Channel Account(string id, ChannelKind kind = ChannelKind.Bluesky) => new(id, kind, $"https://bsky.app/profile/{id}.example", id) { PersonId = Person.IdFor("someone") };

    [Fact]
    public async Task Accounts_that_no_longer_work_are_put_aside_and_feeds_are_not()
    {
        var now = _world.Clock.GetUtcNow();
        ChannelHealth Read(int daysAgo) => new() { LastSuccess = now, NewestEntry = now.AddDays(-daysAgo) };
        await People("someone");
        await Channels(Account("posts"), Account("slow"), Account("silent"), Account("empty"), Account("failing"), Account("unread"), Account("toot", ChannelKind.Mastodon), Feed("feed", person: Person.IdFor("someone")));
        await Health(("posts", Read(1)), ("slow", Read(59)), ("silent", Read(61)), ("empty", new() { LastSuccess = now }), ("failing", Read(2) with { Failures = 5 }), ("toot", Read(100)), ("feed", Read(900)));

        await Recheck.RunAsync();

        Assert.Equal(["empty", "failing", "silent", "toot"], (await States()).Where(s => s.Value == ChannelState.Dormant).Select(s => s.Key).Order());
        Assert.Equal(["feed", "posts", "slow", "unread"], (await new SourcesDesk(_world.Store, _world.Clock).PageAsync()).People.Single().Channels.Select(c => c.Channel.Id).Order());
    }

    [Fact]
    public async Task Someone_who_is_removed_is_read_nowhere_and_comes_back_with_their_places()
    {
        var (sources, x, someone) = (new SourcesDesk(_world.Store, _world.Clock), new XDesk(_world.Store, _world.Clock), Person.IdFor("someone"));
        await x.AddAsync("@someone @other");
        await Channels(Account("one"), Account("two"), Feed("feed", person: someone), Feed("mine"));
        await sources.RemoveAsync("two");

        Assert.True(await sources.RemovePersonAsync(someone));
        Assert.False(await sources.RemovePersonAsync(someone));
        Assert.Equal(["other"], (await x.GetAsync()).Handles);
        var page = await sources.PageAsync();
        Assert.Equal(("other", "mine"), (page.People.Single().Person.Name, page.Others.Single().Channel.Id));
        Assert.DoesNotContain((await States()).Where(s => s.Key != "mine"), s => s.Value == ChannelState.Active);

        // Nobody looks for them, and older items keep their name.
        BlueskyAccount("one.example", "2026-11-20T10:00:00Z");
        await Recheck.RunAsync();
        Assert.Equal(ChannelState.Dormant, (await States())["one"]);
        Assert.Equal("someone", (await ChannelDirectory.LoadAsync(_world.Store)).PersonNameOf("one"));

        await x.AddAsync("@SomeOne");
        Assert.Equal((ChannelState.Active, ChannelState.Removed, ChannelState.Active), ((await States())["one"], (await States())["two"], (await States())["feed"]));
        Assert.Equal(2, (await sources.PageAsync()).People.Count);
    }

    // ---- Spending settings

    private SettingsDesk Settings => new(_world.Store, _world.Clock);

    [Fact]
    public async Task The_limit_can_be_changed_and_takes_effect_on_the_next_call()
    {
        await new Spending(_world.Store, _world.Clock).RecordAsync(Step.Ask, "claude-opus-5-5", new ClaudeUsage(1_000_000, 0));
        Assert.False((await new Spending(_world.Store, _world.Clock).MonthAsync()).LimitReached);
        Assert.True(await Settings.SetLimitAsync(3));
        await Assert.ThrowsAsync<ClaudeLimitException>(() => _world.Steps.AskAsync<object>(Step.Screen, "", new { }, Schema.Of()));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task A_limit_that_makes_no_sense_is_refused(int limit)
    {
        Assert.False(await Settings.SetLimitAsync(limit));
        Assert.Equal(20, (await Settings.GetAsync()).MonthlyLimit);
    }

    [Theory]
    [InlineData(Step.Screen, "claude-haiku-5-5", false)]
    [InlineData(Step.Screen, "claude-sonnet-5-6", true)]
    [InlineData(Step.Screen, "claude-opus-5-5", true)]
    [InlineData(Step.Edition, "claude-sonnet-5-6", true)]
    [InlineData(Step.Edition, "claude-haiku-5-5", true)]
    public async Task The_model_of_a_step_can_be_changed_and_takes_effect_on_the_next_call(string step, string model, bool thinking)
    {
        // Only Haiku can do without thinking, and only where the step doesn't want it.
        Assert.True(await Settings.SetModelAsync(step, model));
        _world.Claude.On(step, _ => _world.Claude.Raw("{}"));
        await _world.Steps.AskAsync<object>(step, "", new { }, Schema.Of());
        Assert.Equal((model, thinking), (_world.Claude.Calls.Single().Model, _world.Claude.Calls.Single().Thinking));
    }

    [Theory]
    [InlineData(Step.Screen, "gpt")]
    [InlineData(Step.Screen, "")]
    [InlineData("nonsense", "claude-haiku-5-5")]
    public async Task Models_and_steps_that_are_not_known_are_refused(string step, string model)
    {
        Assert.False(await Settings.SetModelAsync(step, model));
        Assert.Empty((await Settings.GetAsync()).Models);
    }

    [Fact]
    public async Task Changing_one_setting_leaves_the_others()
    {
        await Settings.SetLimitAsync(7);
        await Settings.SetModelAsync(Step.Screen, "claude-sonnet-5-6");
        Assert.Equal((7m, "claude-sonnet-5-6", false), ((await Settings.GetAsync()).MonthlyLimit, (await Settings.GetAsync()).Models[Step.Screen], (await Settings.GetAsync()).Nitter.On));
    }

    [Fact]
    public async Task The_expected_cost_of_each_model_comes_from_what_was_used()
    {
        var spending = new Spending(_world.Store, _world.Clock);
        for (var i = 0; i < 15; i++)
        {
            await spending.RecordAsync(Step.Edition, "claude-opus-5-5", new ClaudeUsage(100_000, 10_000));
            _world.Clock.Advance(TimeSpan.FromDays(1));
        }
        var edition = (await Settings.ChoicesAsync()).Single(c => c.Step == Step.Edition);
        Assert.Equal("claude-sonnet-5-6", edition.Model);
        // 15 days of use become 30: 3 million tokens in and 0.3 million out.
        Assert.Equal([("claude-haiku-5-5", 0.45m), ("claude-sonnet-5-6", 9m), ("claude-opus-5-5", 18m)], edition.Costs.Select(c => (c.Model, Math.Round(c.PerMonth!.Value, 2))));
    }

    [Fact]
    public async Task Without_any_use_no_cost_is_expected() =>
        Assert.All((await Settings.ChoicesAsync()).SelectMany(c => c.Costs), c => Assert.Null(c.PerMonth));

    [Fact]
    public async Task A_single_day_of_use_is_not_enough_to_expect_a_month()
    {
        await new Spending(_world.Store, _world.Clock).RecordAsync(Step.Edition, "claude-opus-5-5", new ClaudeUsage(100_000, 10_000));
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.All((await Settings.ChoicesAsync()).SelectMany(c => c.Costs), c => Assert.Null(c.PerMonth));
    }

    public void Dispose() => _world.Dispose();
}
