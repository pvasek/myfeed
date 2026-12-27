using System.Text.Json;
using YourFeed.Channels.Sources;
using YourFeed.Core;
using YourFeed.Core.Asking;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;
using YourFeed.Tests.Collecting;
using YourFeed.Tests.Editing;

namespace YourFeed.Tests.Sources;

/// <summary>Finding a person elsewhere, by their X handle.</summary>
public sealed class ResolverTests : IDisposable
{
    private readonly EditingWorld _world = new();
    private readonly FakeWeb _web = new();
    private const string Recent = "2026-11-20T10:00:00Z", Old = "2023-05-01T10:00:00Z";

    private Resolver Resolver => new(_web, _world.Store, _world.Steps, ["social.example", "other.example"]);
    private SuggestionDesk Desk => new(_world.Store, _world.Clock);
    private Task<IReadOnlyList<Suggestion>> Resolve(string handle = "Some_One", string? site = null) => Resolver.ResolveAsync(handle, site);

    private const string Api = "https://public.api.bsky.app/xrpc/";

    private void BlueskyAccount(string handle, string description = "", string? lastPost = Recent, string name = "Some One")
    {
        var actor = new { did = "did:" + handle, handle, displayName = name, description };
        _web.Serve($"{Api}app.bsky.actor.getProfile?actor={handle}", JsonSerializer.Serialize(actor), "application/json");
        object[] feed = lastPost is null ? [] : [new { post = new { uri = $"at://did:{handle}/app.bsky.feed.post/1", author = new { did = "did:" + handle, handle }, record = new { text = "Hello there.", createdAt = lastPost } } }];
        _web.Serve($"{Api}app.bsky.feed.getAuthorFeed?actor={handle}&limit=50&filter=posts_and_author_threads", JsonSerializer.Serialize(new { feed }), "application/json");
    }

    private void BlueskySearch(string query, params (string Handle, string Description)[] actors) =>
        _web.Serve($"{Api}app.bsky.actor.searchActors?q={query}&limit=5", JsonSerializer.Serialize(new { actors = actors.Select(a => new { did = "did:" + a.Handle, handle = a.Handle, displayName = "X", description = a.Description }) }), "application/json");

    private void MastodonAccount(string instance, string user, string note = "", object[]? fields = null, string lastPost = Recent)
    {
        _web.Serve($"https://{instance}/api/v1/accounts/lookup?acct={user}", JsonSerializer.Serialize(new { id = "7", username = user, display_name = "Some One", note, fields = fields ?? [] }), "application/json");
        _web.Serve($"https://{instance}/api/v1/accounts/7/statuses?exclude_replies=true&exclude_reblogs=true&limit=40", JsonSerializer.Serialize(new[] { new { id = "1", created_at = lastPost, content = "<p>Hi there.</p>", url = $"https://{instance}/@{user}/1", account = new { id = "7" } } }), "application/json");
    }

    private void Site(string address, string html = "", bool feed = true)
    {
        var root = address.TrimEnd('/');
        _web.Serve(address, $"<html><head>{(feed ? $"<link rel=alternate type='application/rss+xml' href='{root}/feed.xml'>" : "")}</head><body>{html}</body></html>", "text/html");
        if (feed) _web.Serve(root + "/feed.xml", Feeds.Rss(("1", "First", "Fri, 20 Nov 2026 10:00:00 GMT")).Replace("<title>Example</title>", "<title>Their blog</title>"));
    }

    // ---- Direct lookups

    [Fact]
    public async Task An_account_with_the_same_handle_is_suggested_with_weak_evidence()
    {
        BlueskyAccount("someone.bsky.social");
        var s = Assert.Single(await Resolve("someone"));
        Assert.Equal((ChannelKind.Bluesky, "https://bsky.app/profile/someone.bsky.social", false), (s.Kind, s.Address, s.IsStrong));
        Assert.Equal(DateTimeOffset.Parse(Recent), s.LastPost);
        Assert.Contains("same handle", s.Evidence);
    }

    [Theory]
    [InlineData("Find me on x.com/Some_One")]
    [InlineData("https://twitter.com/some_one")]
    public async Task An_account_that_names_the_x_account_is_strong_evidence(string description)
    {
        BlueskySearch("Some_One", ("other-name.example", description));
        BlueskyAccount("other-name.example", description);
        var s = Assert.Single(await Resolve());
        Assert.True(s.IsStrong);
        Assert.Contains("X account", s.Evidence);
    }

    [Fact]
    public async Task Someone_with_another_handle_who_names_nobody_is_not_suggested()
    {
        BlueskySearch("Some_One", ("someone-else.example", "Just a person"));
        BlueskyAccount("someone-else.example", "Just a person");
        Assert.Empty(await Resolve());
    }

    [Fact]
    public async Task A_longer_x_handle_in_the_description_is_someone_else()
    {
        BlueskySearch("Some_One", ("x.example", "x.com/some_one_else"));
        BlueskyAccount("x.example", "x.com/some_one_else");
        Assert.Empty(await Resolve());
    }

    [Fact]
    public async Task A_mirror_is_suggested_and_labelled()
    {
        BlueskyAccount("some-one.xmirror.bot");
        var s = Assert.Single(await Resolve());
        Assert.True(s.IsMirror);
        Assert.Contains("someone else copies", s.Evidence);
    }

    [Fact]
    public async Task Mastodon_instances_are_asked()
    {
        MastodonAccount("other.example", "Some_One");
        var s = Assert.Single(await Resolve());
        Assert.Equal((ChannelKind.Mastodon, "https://other.example/@Some_One", false), (s.Kind, s.Address, s.IsStrong));
    }

    [Fact]
    public async Task A_verified_link_to_the_given_site_is_strong_evidence()
    {
        Site("https://someone.example/");
        MastodonAccount("social.example", "Some_One", fields: [new { name = "Web", value = "<a href=\"https://someone.example\">x</a>", verified_at = "2026-01-01T00:00:00Z" }]);
        Assert.True((await Resolve(site: "someone.example")).Single(s => s.Kind == ChannelKind.Mastodon).IsStrong);
    }

    [Fact]
    public async Task An_unverified_link_is_weak_evidence()
    {
        Site("https://someone.example/");
        MastodonAccount("social.example", "Some_One", fields: [new { name = "Web", value = "<a href=\"https://someone.example\">x</a>", verified_at = (string?)null }]);
        Assert.False((await Resolve(site: "someone.example")).Single(s => s.Kind == ChannelKind.Mastodon).IsStrong);
    }

    [Fact]
    public async Task The_feed_of_a_site_the_owner_gives_is_strong_evidence()
    {
        Site("https://someone.example/");
        var s = Assert.Single(await Resolve(site: "someone.example"));
        Assert.Equal((ChannelKind.Feed, "https://someone.example/feed.xml", "Their blog", true), (s.Kind, s.Address, s.Title, s.IsStrong));
    }

    [Fact]
    public async Task Accounts_linked_from_the_site_are_followed_up_and_strong()
    {
        Site("https://someone.example/", "<a href='https://bsky.app/profile/quite.different'>b</a> <a rel='me' href='https://far.example/@nick'>m</a> <a href='https://news.example/@author'>a writer</a>");
        BlueskyAccount("quite.different");
        MastodonAccount("far.example", "nick");
        MastodonAccount("news.example", "author");
        var found = await Resolve(site: "https://someone.example/");
        Assert.Equal(["https://bsky.app/profile/quite.different", "https://far.example/@nick", "https://someone.example/feed.xml"], found.Select(s => s.Address).Order());
        Assert.All(found, s => Assert.True(s.IsStrong));
    }

    [Fact]
    public async Task An_account_without_any_post_is_not_suggested()
    {
        BlueskyAccount("someone.bsky.social", lastPost: null);
        Assert.Empty(await Resolve("someone"));
    }

    [Fact]
    public async Task An_account_that_was_given_up_is_found_with_its_last_post_but_not_taken()
    {
        BlueskyAccount("someone.bsky.social", lastPost: Old);
        var s = Assert.Single(await Resolve("someone"));
        Assert.Equal(2023, s.LastPost!.Value.Year);
        await Desk.TakeAsync([s], hasXToken: true);
        Assert.Empty(await Desk.WaitingAsync());
        Assert.Empty(await Channels());
    }

    [Fact]
    public async Task Strong_evidence_comes_first_and_then_the_latest_post()
    {
        Site("https://someone.example/");
        BlueskyAccount("someone.bsky.social", lastPost: Old);
        MastodonAccount("social.example", "someone");
        Assert.Equal([ChannelKind.Feed, ChannelKind.Mastodon, ChannelKind.Bluesky], (await Resolve("someone", "someone.example")).Select(s => s.Kind));
    }

    [Fact]
    public async Task What_is_already_followed_is_not_suggested()
    {
        await _world.Store.TryCreateAsync(Documents.Channels, new ChannelList([
            new Channel(Channel.IdFor(ChannelKind.Bluesky, "https://bsky.app/profile/someone.bsky.social"), ChannelKind.Bluesky, "https://bsky.app/profile/someone.bsky.social", "x")]));
        BlueskyAccount("someone.bsky.social");
        Assert.Empty(await Resolve("someone"));
    }

    [Fact]
    public async Task A_rejected_match_is_never_suggested_again()
    {
        BlueskyAccount("someone.bsky.social");
        var s = Assert.Single(await Resolve("someone"));
        await Desk.AddAsync([s]);
        await Desk.RejectAsync(s.Id);

        Assert.Empty(await Resolve("someone"));
        Assert.Empty(await Desk.WaitingAsync());
    }

    [Fact]
    public async Task Rejecting_one_account_leaves_others_on_the_same_network_possible()
    {
        BlueskyAccount("someone.bsky.social");
        var s = Assert.Single(await Resolve("someone"));
        await Desk.AddAsync([s]);
        await Desk.RejectAsync(s.Id);
        BlueskySearch("someone", ("real.example", "x.com/someone"));
        BlueskyAccount("real.example", "x.com/someone");

        Assert.Equal("https://bsky.app/profile/real.example", Assert.Single(await Resolve("someone")).Address);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a b")]
    [InlineData("sixteen_chars_xx")]
    [InlineData("")]
    public async Task What_is_not_a_handle_is_not_looked_up(string handle)
    {
        Assert.Empty(await Resolve(handle));
        Assert.Empty(_web.Requests);
    }

    [Fact]
    public async Task A_network_that_fails_does_not_stop_the_others()
    {
        _web.Serve($"{Api}app.bsky.actor.searchActors?q=Some_One&limit=5", "<html>", "text/html").Fail("https://social.example/api/v1/accounts/lookup?acct=Some_One", "The site refused the request (403).");
        MastodonAccount("other.example", "Some_One");
        Assert.Single(await Resolve());
    }

    // ---- Claude suggests

    private void Guesses(params string[] sites) => _world.Claude.On(Step.Resolve, _ => (object)new { name = "Some One", sites });

    [Fact]
    public async Task A_site_Claude_suggests_is_checked_and_shown_with_weak_evidence()
    {
        Guesses("https://someone.example/");
        Site("https://someone.example/");
        var s = Assert.Single(await Resolve());
        Assert.Equal(("https://someone.example/feed.xml", false), (s.Address, s.IsStrong));
        Assert.Contains("guess", s.Evidence);
        Assert.Equal("claude-opus-5-5", _world.Claude.CallsTo(Step.Resolve).Single().Model);
    }

    [Theory]
    [InlineData("<a href='https://x.com/some_one'>X</a>", true)]
    [InlineData("<a href='https://twitter.com/Some_One/'>X</a>", true)]
    [InlineData("<a href='https://x.com/somebody'>X</a>", false)]
    [InlineData("I am x.com/some_one", false)]
    [InlineData("<a href='https://x.com/some_one'>X</a> <a href='https://x.com/some_one/status/1'>a post</a> <a href='https://x.com/intent/post?text=x'>share</a>", true)]
    [InlineData("<a href='https://x.com/some_one'>X</a> <a href='https://twitter.com/another'>Y</a>", false)]
    public async Task A_suggested_site_that_links_to_the_x_account_is_strong_evidence(string html, bool strong)
    {
        Guesses("https://someone.example/");
        Site("https://someone.example/", html);
        Assert.Equal(strong, (await Resolve()).Single(s => s.Kind == ChannelKind.Feed).IsStrong);
    }

    [Theory]
    [InlineData("comments/feed")]
    [InlineData("jobs/rss.xml")]
    [InlineData("events/feed")]
    [InlineData("blog/comments/default?alt=rss")]
    public async Task Feeds_of_comments_jobs_and_events_are_not_suggested(string path)
    {
        _web.Serve("https://someone.example/", $"<link rel=alternate type='application/rss+xml' href='/{path}'><link rel=alternate type='application/rss+xml' href='/blog/feed.xml'>", "text/html");
        foreach (var feed in new[] { path, "blog/feed.xml" }) _web.Serve("https://someone.example/" + feed, Feeds.Rss(("1", "First", "Fri, 20 Nov 2026 10:00:00 GMT")));
        Assert.Equal(["https://someone.example/blog/feed.xml"], (await Resolve(site: "someone.example")).Select(s => s.Address));
    }

    [Fact]
    public async Task Accounts_linked_from_a_guess_are_only_as_good_as_the_guess()
    {
        Guesses("https://someone.example/");
        Site("https://someone.example/", "<a href='https://bsky.app/profile/quite.different'>b</a>");
        BlueskyAccount("quite.different");
        Assert.All(await Resolve(), s => Assert.False(s.IsStrong));
    }

    [Fact]
    public async Task A_suggested_site_that_cannot_be_read_is_dropped()
    {
        Guesses("https://gone.example/", "https://someone.example/", "nonsense", "javascript:alert(1)");
        Site("https://someone.example/");
        Assert.Single(await Resolve());
    }

    [Fact]
    public async Task At_most_five_suggestions_are_fetched()
    {
        Guesses([.. Enumerable.Range(0, 9).Select(i => $"https://site{i}.example/")]);
        for (var i = 0; i < 9; i++) Site($"https://site{i}.example/");
        Assert.Equal(5, (await Resolve()).Count);
    }

    [Fact]
    public async Task Without_Claude_the_direct_lookups_still_work()
    {
        BlueskyAccount("someone.bsky.social");
        _world.Claude.On(Step.Resolve, _ => throw new ClaudeFailedException("500"));
        Assert.Single(await Resolve("someone"));

        await _world.Store.TryCreateAsync(Documents.Settings, new Settings { MonthlyLimit = 0 });
        _world.Claude.Calls.Clear();
        Assert.Single(await Resolve("someone"));
        Assert.Empty(_world.Claude.Calls);
    }

    [Fact]
    public async Task Claude_is_not_asked_when_the_owner_gave_the_site()
    {
        Site("https://someone.example/");
        await Resolve(site: "someone.example");
        Assert.Empty(_world.Claude.Calls);
    }

    // ---- Deciding

    private async Task<Suggestion> Suggested()
    {
        await Desk.AddHandlesAsync("someone");
        BlueskyAccount("someone.bsky.social");
        var s = Assert.Single(await Resolve("someone"));
        await Desk.AddAsync([s]);
        return s;
    }

    private async Task<IReadOnlyList<Channel>> Channels() => (await _world.Store.ReadAsync<ChannelList>(Documents.Channels))?.Value.Channels ?? [];

    [Fact]
    public async Task What_is_certain_is_followed_and_the_rest_waits_for_the_reader()
    {
        Site("https://someone.example/");
        MastodonAccount("other.example", "Some_One");
        var (followed, waiting) = await Desk.TakeAsync(await Resolve(site: "someone.example"), hasXToken: true);
        Assert.Equal((ChannelKind.Feed, ChannelKind.Mastodon), (Assert.Single(followed).Kind, Assert.Single(waiting).Kind));
        Assert.Equal((ChannelKind.Feed, ChannelState.Active, Person.IdFor("some_one")), (Assert.Single(await Channels()).Kind, (await Channels())[0].State, (await Channels())[0].PersonId));
        Assert.Equal(ChannelKind.Mastodon, Assert.Single(await Desk.WaitingAsync()).Kind);
    }

    [Theory]
    [InlineData("Ada Lovelace", true)]
    [InlineData("Ada Lovelace 🦋 (she/her)", true)]
    [InlineData("Dr. ADA LÓVELACE", true)]
    [InlineData("Ada", false)]
    [InlineData("Adam Lovelacey", false)]
    public async Task The_same_handle_with_the_name_Claude_knows_is_certain(string shown, bool isCertain)
    {
        _world.Claude.On(Step.Resolve, _ => (object)new { name = "Ada Lovelace", sites = Array.Empty<string>() });
        BlueskyAccount("someone.bsky.social", name: shown);
        Assert.Equal(isCertain, Assert.Single(await Resolve("someone")).IsStrong);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ada")]
    public async Task One_word_or_no_name_makes_nothing_certain(string name)
    {
        _world.Claude.On(Step.Resolve, _ => (object)new { name, sites = Array.Empty<string>() });
        BlueskyAccount("someone.bsky.social", name: "Ada");
        Assert.False(Assert.Single(await Resolve("someone")).IsStrong);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task A_copy_of_the_posts_on_x_is_offered_only_when_x_itself_is_not_read(bool hasXToken, int offered)
    {
        await new XDesk(_world.Store, _world.Clock).AddAsync("Some_One");
        BlueskyAccount("some-one.xmirror.bot");
        await Desk.TakeAsync(await Resolve(), hasXToken);
        Assert.Equal(offered, (await Desk.WaitingAsync()).Count);
        Assert.Empty(await Channels());
    }

    [Fact]
    public async Task What_was_removed_by_hand_is_not_found_again()
    {
        var s = await Suggested();
        await Desk.ConfirmAsync(s.Id);
        await new SourcesDesk(_world.Store, _world.Clock).RemoveAsync((await Channels()).Single().Id);
        Assert.Empty(await Resolve("someone"));
    }

    [Fact]
    public async Task A_confirmed_suggestion_becomes_a_channel_of_the_person()
    {
        var s = await Suggested();
        Assert.True(await Desk.ConfirmAsync(s.Id));

        var channel = Assert.Single(await Channels());
        Assert.Equal((ChannelState.Active, Person.IdFor("someone")), (channel.State, channel.PersonId));
        Assert.Empty(await Desk.WaitingAsync());
    }

    [Fact]
    public async Task A_mirror_stays_marked_as_one()
    {
        BlueskyAccount("some-one.xmirror.bot");
        var s = Assert.Single(await Resolve());
        await Desk.AddAsync([s]);
        await Desk.ConfirmAsync(s.Id);
        Assert.True(Assert.Single(await Channels()).IsMirror);
    }

    [Fact]
    public async Task Deciding_about_something_that_is_not_waiting_changes_nothing()
    {
        Assert.False(await Desk.ConfirmAsync("nothing"));
        Assert.False(await Desk.RejectAsync("nothing"));
        Assert.Empty(await Channels());
    }

    [Fact]
    public async Task Suggesting_the_same_again_is_one_suggestion()
    {
        var s = await Suggested();
        await Desk.AddAsync([s]);
        Assert.Single(await Desk.WaitingAsync());
    }

    // ---- Many handles

    [Fact]
    public async Task Handles_links_and_at_signs_are_accepted_and_repeats_and_known_people_skipped()
    {
        await Desk.AddHandlesAsync("known");
        var added = await Desk.AddHandlesAsync("@one, two\nhttps://x.com/three https://twitter.com/four/status/1;x.com/Five\tONE known @Known not-a-handle https://example.com/six");

        Assert.Equal(["one", "two", "three", "four", "Five"], added.Select(p => p.XHandle));
        Assert.Equal(6, (await _world.Store.ReadAsync<PeopleList>(Documents.People))!.Value.People.Count);
    }

    [Fact]
    public async Task The_words_x_and_i_are_not_people() => Assert.Empty(await Desk.AddHandlesAsync("https://x.com/i/lists/1 https://x.com/home"));

    [Fact]
    public async Task A_pasted_list_waits_in_a_queue_and_a_run_works_through_it()
    {
        await Desk.AddHandlesAsync("someone other");
        BlueskyAccount("someone.bsky.social"); BlueskyAccount("other.bsky.social");
        await Desk.EnqueueAsync(["someone", "other"]);
        Assert.Equal(2, (await Desk.QueueAsync()).Count);

        await new ResolveStage(Resolver, Desk, hasXToken: true).RunAsync();

        Assert.Empty(await Desk.QueueAsync());
        Assert.Equal(["other", "someone"], (await Desk.WaitingAsync()).Select(s => s.Handle).Order());
    }

    [Fact]
    public async Task A_run_takes_only_so_many_and_the_rest_waits()
    {
        await Desk.EnqueueAsync([.. Enumerable.Range(0, 50).Select(i => "h" + i)]);
        await new ResolveStage(Resolver, Desk, hasXToken: true).RunAsync();
        Assert.Equal(30, (await Desk.QueueAsync()).Count);
    }

    [Fact]
    public async Task An_interrupted_run_loses_no_handle()
    {
        await Desk.EnqueueAsync(["a", "b", "c"]);
        using var stop = new CancellationTokenSource();
        _world.Claude.On(Step.Resolve, call => { if (call.Data.Contains("\"b\"")) { stop.Cancel(); throw new OperationCanceledException(stop.Token); } return _world.Claude.Reply(new { name = "", sites = Array.Empty<string>() }); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ResolveStage(Resolver, Desk, hasXToken: true).RunAsync(stop.Token));
        Assert.Equal(["b", "c"], await Desk.QueueAsync());
    }

    [Fact]
    public async Task Queueing_the_same_handle_twice_is_queueing_it_once()
    {
        await Desk.EnqueueAsync(["a", "b"]);
        await Desk.EnqueueAsync(["B", "c"]);
        Assert.Equal(["a", "b", "c"], await Desk.QueueAsync());
    }

    // ---- Adding accounts directly

    [Theory]
    [InlineData("someone.bsky.social")]
    [InlineData("@someone.bsky.social")]
    [InlineData("https://bsky.app/profile/someone.bsky.social")]
    [InlineData("bsky.app/profile/someone.bsky.social")]
    public async Task A_bluesky_account_is_previewed_by_handle_or_link(string typed)
    {
        BlueskyAccount("someone.bsky.social");
        var found = await new AccountFinder(_web, _world.Store).PreviewAsync(ChannelKind.Bluesky, typed);
        Assert.Equal(("https://bsky.app/profile/someone.bsky.social", "Some One · Bluesky", false), (found.Address, found.Title, found.IsFollowed));
        Assert.Equal(["Hello there."], found.Latest.Select(e => e.Title));
    }

    [Theory]
    [InlineData("@someone@social.example")]
    [InlineData("someone@social.example")]
    [InlineData("https://social.example/@someone")]
    [InlineData("social.example/@someone")]
    public async Task A_mastodon_account_is_previewed_by_address_or_link(string typed)
    {
        MastodonAccount("social.example", "someone");
        var found = await new AccountFinder(_web, _world.Store).PreviewAsync(ChannelKind.Mastodon, typed);
        Assert.Equal(("https://social.example/@someone", "Some One · Mastodon"), (found.Address, found.Title));
    }

    [Theory]
    [InlineData(ChannelKind.Bluesky, "")]
    [InlineData(ChannelKind.Bluesky, "not a handle")]
    [InlineData(ChannelKind.Bluesky, "https://example.com/someone")]
    [InlineData(ChannelKind.Mastodon, "someone")]
    [InlineData(ChannelKind.Mastodon, "@someone@")]
    [InlineData(ChannelKind.Mastodon, "https://social.example/about")]
    public async Task What_is_not_an_account_is_explained(ChannelKind kind, string typed)
    {
        await Assert.ThrowsAsync<FetchException>(() => new AccountFinder(_web, _world.Store).PreviewAsync(kind, typed));
        Assert.Empty(_web.Requests);
    }

    [Fact]
    public async Task An_account_that_is_followed_is_recognised()
    {
        BlueskyAccount("someone.bsky.social");
        await new SourcesDesk(_world.Store, _world.Clock).AddAsync(new NewChannel(ChannelKind.Bluesky, "https://bsky.app/profile/someone.bsky.social", "x"));
        Assert.True((await new AccountFinder(_web, _world.Store).PreviewAsync(ChannelKind.Bluesky, "someone.bsky.social")).IsFollowed);
    }

    public void Dispose() => _world.Dispose();
}
