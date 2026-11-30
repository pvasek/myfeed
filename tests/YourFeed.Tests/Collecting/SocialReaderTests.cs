using System.Text.Json;
using YourFeed.Channels.Social;
using YourFeed.Core;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;

namespace YourFeed.Tests.Collecting;

public sealed class SocialReaderTests
{
    private readonly FakeWeb _web = new();

    private static string Saved(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Saved", "social", name));

    // ---- Bluesky

    private const string Profile = "https://bsky.app/profile/someone.example";
    private const string BlueskyApi = "https://public.api.bsky.app/xrpc/app.bsky.feed.getAuthorFeed?actor=someone.example&limit=50&filter=posts_and_author_threads";

    private static object Post(string key, string text, object? embed = null, object? reply = null, string handle = "someone.example", int minute = 0, object[]? facets = null) => new
    {
        uri = $"at://did:plc:{handle}/app.bsky.feed.post/{key}", author = new { did = "did:plc:" + handle, handle },
        record = new { text, createdAt = $"2026-11-27T10:{minute:00}:00Z", reply, facets }, embed, indexedAt = "2026-11-27T10:00:00Z",
    };

    private static object ReplyTo(string key, string handle = "someone.example") =>
        new { root = new { uri = $"at://did:plc:{handle}/app.bsky.feed.post/{key}" }, parent = new { uri = $"at://did:plc:{handle}/app.bsky.feed.post/{key}" } };

    private static object External(string uri, string title = "Card title") => new { external = new { uri, title, thumb = "https://cdn.example/thumb.jpg" } };

    private async Task<IReadOnlyList<Entry>> Bluesky(params object[] feed)
    {
        _web.Serve(BlueskyApi, JsonSerializer.Serialize(new { feed }), "application/json");
        return (await new BlueskyReader(_web).FetchAsync(new Channel("b", ChannelKind.Bluesky, Profile, "Someone"), new FetchCursor())).Entries;
    }

    [Fact]
    public async Task A_saved_real_bluesky_feed_is_read_without_reposts_and_without_a_key()
    {
        _web.Serve(BlueskyApi, Saved("bluesky.json"), "application/json");
        var entries = (await new BlueskyReader(_web).FetchAsync(new Channel("b", ChannelKind.Bluesky, Profile, "x"), new FetchCursor())).Entries;

        Assert.NotEmpty(entries);
        Assert.All(entries, e =>
        {
            Assert.True(e.IsPost);
            Assert.Contains("/profile/bsky.app/post/", e.PostLink);
            Assert.NotEqual("", e.Title);
            Assert.NotNull(e.Published);
        });
    }

    [Fact]
    public async Task A_post_without_a_link_appears_under_its_first_sentence_and_leads_to_itself()
    {
        var entry = Assert.Single(await Bluesky(new { post = Post("1", "First sentence. Second sentence.") }));
        Assert.Equal(("First sentence.", "https://bsky.app/profile/someone.example/post/1", "https://bsky.app/profile/someone.example/post/1"), (entry.Title, entry.Link, entry.PostLink));
        Assert.Equal(("First sentence. Second sentence.", "First sentence. Second sentence."), (entry.Excerpt, entry.FullText));
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero), entry.Published);
    }

    [Fact]
    public async Task A_post_with_a_link_card_leads_to_the_page()
    {
        var entry = Assert.Single(await Bluesky(new { post = Post("1", "Look at this", External("https://example.com/article")) }));
        Assert.Equal(("https://example.com/article", "https://bsky.app/profile/someone.example/post/1", "https://cdn.example/thumb.jpg"), (entry.Link, entry.PostLink, entry.Image));
    }

    [Fact]
    public async Task A_link_in_the_text_counts_when_there_is_no_card()
    {
        var facets = new object[] { new { features = new object[] { new Dictionary<string, string> { ["$type"] = "app.bsky.richtext.facet#link", ["uri"] = "https://example.com/a" } } } };
        Assert.Equal("https://example.com/a", Assert.Single(await Bluesky(new { post = Post("1", "See example.com/a", facets: facets) })).Link);
    }

    [Fact]
    public async Task Links_within_the_network_are_not_the_subject() =>
        Assert.EndsWith("/post/1", Assert.Single(await Bluesky(new { post = Post("1", "Settings", External("https://bsky.app/settings")) })).Link);

    [Fact]
    public async Task A_picture_of_the_post_is_taken() =>
        Assert.Equal("https://cdn.example/full.jpg", Assert.Single(await Bluesky(new { post = Post("1", "Look", new { images = new[] { new { fullsize = "https://cdn.example/full.jpg" } } }) })).Image);

    [Fact]
    public async Task Reposts_and_replies_to_others_are_skipped() =>
        Assert.Equal(["Mine."], (await Bluesky(
            new { post = Post("1", "Mine.") },
            new { post = Post("2", "Theirs.", handle: "other.example"), reason = new { by = new { handle = "someone.example" } } },
            new { post = Post("3", "My reply.", reply: ReplyTo("9", "other.example")) })).Select(e => e.Title));

    [Fact]
    public async Task A_post_with_nothing_but_a_card_appears_under_the_cards_title() =>
        Assert.Equal("Card title", Assert.Single(await Bluesky(new { post = Post("1", "", External("https://example.com/a")) })).Title);

    [Fact]
    public async Task A_post_with_nothing_to_show_is_skipped() => Assert.Empty(await Bluesky(new { post = Post("1", "") }));

    [Fact]
    public async Task A_thread_by_the_author_is_one_entry()
    {
        var entry = Assert.Single(await Bluesky(
            new { post = Post("3", "Third, with a link.", External("https://example.com/a"), ReplyTo("1"), minute: 2) },
            new { post = Post("2", "Second.", reply: ReplyTo("1"), minute: 1) },
            new { post = Post("1", "First.") }));
        Assert.Equal(("First.", "First.\n\nSecond.\n\nThird, with a link.", "https://example.com/a"), (entry.Title, entry.FullText, entry.Link));
        Assert.EndsWith(".post/1", entry.SourceId);
        Assert.Equal(0, entry.Published!.Value.Minute);
    }

    [Fact]
    public async Task A_thread_that_continues_is_still_the_same_entry() =>
        Assert.EndsWith(".post/1", Assert.Single(await Bluesky(new { post = Post("5", "Much later.", reply: ReplyTo("1"), minute: 9) })).SourceId);

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"error\":\"InvalidRequest\"}")]
    public async Task An_answer_that_is_not_a_feed_is_a_failure(string body)
    {
        _web.Serve(BlueskyApi, body, "application/json");
        await Assert.ThrowsAsync<FetchException>(() => new BlueskyReader(_web).FetchAsync(new Channel("b", ChannelKind.Bluesky, Profile, "x"), new FetchCursor()));
    }

    // ---- Mastodon

    private const string Account = "https://social.example/@someone";
    private const string Lookup = "https://social.example/api/v1/accounts/lookup?acct=someone";
    private const string Statuses = "https://social.example/api/v1/accounts/42/statuses?exclude_replies=true&exclude_reblogs=true&limit=40";

    private static object Status(string id, string content, string? card = null, string? replyTo = null, string? replyAccount = null, int minute = 0, object? reblog = null) => new
    {
        id, created_at = $"2026-11-27T10:{minute:00}:00.000Z", content, url = $"https://social.example/@someone/{id}", in_reply_to_id = replyTo, in_reply_to_account_id = replyAccount,
        reblog, account = new { id = "42" }, card = card is null ? null : new { url = card, title = "Card title", image = "https://cdn.example/card.jpg" },
        media_attachments = Array.Empty<object>(),
    };

    private async Task<IReadOnlyList<Entry>> Read() =>
        (await new MastodonReader(_web).FetchAsync(new Channel("m", ChannelKind.Mastodon, Account, "Someone"), new FetchCursor())).Entries;

    private Task<IReadOnlyList<Entry>> Mastodon(params object[] statuses)
    {
        _web.Serve(Lookup, "{\"id\":\"42\"}", "application/json").Serve(Statuses, JsonSerializer.Serialize(statuses), "application/json");
        return Read();
    }

    [Fact]
    public async Task A_saved_real_mastodon_account_is_read()
    {
        _web.Serve(Lookup, "{\"id\":\"42\"}", "application/json").Serve(Statuses, Saved("mastodon.json"), "application/json");
        var entries = await Read();
        Assert.NotEmpty(entries);
        Assert.All(entries, e => { Assert.True(e.IsPost); Assert.DoesNotContain("<", e.Title + e.Excerpt); Assert.StartsWith("https://mastodon.social/@Mastodon/", e.PostLink); });
    }

    [Fact]
    public async Task A_status_becomes_an_entry_in_plain_text()
    {
        var entry = Assert.Single(await Mastodon(Status("1", "<p>First sentence. <b>Second</b> &amp; last.</p>", "https://example.com/a")));
        Assert.Equal(("First sentence.", "First sentence. Second & last.", "https://example.com/a", "https://social.example/@someone/1", "https://cdn.example/card.jpg"),
            (entry.Title, entry.Excerpt, entry.Link, entry.PostLink, entry.Image));
    }

    [Fact]
    public async Task Without_a_card_the_first_link_that_is_not_a_mention_or_a_hashtag_counts() =>
        Assert.Equal("https://example.com/a", Assert.Single(await Mastodon(Status("1",
            "<p><a class=\"mention hashtag\" href=\"https://social.example/tags/x\">#x</a> <a class=\"u-url mention\" href=\"https://other.example/@y\">@y</a> see <a href=\"https://example.com/a\">this</a></p>"))).Link);

    [Fact]
    public async Task Boosts_and_replies_to_others_are_skipped_even_when_the_server_sends_them() =>
        Assert.Equal(["Mine."], (await Mastodon(Status("1", "<p>Mine.</p>"), Status("2", "<p>Theirs.</p>", reblog: new { id = "9" }), Status("3", "<p>To you.</p>", replyTo: "8", replyAccount: "77"))).Select(e => e.Title));

    [Fact]
    public async Task A_thread_on_mastodon_is_one_entry()
    {
        var entry = Assert.Single(await Mastodon(
            Status("3", "<p>Third.</p>", replyTo: "2", replyAccount: "42", minute: 2),
            Status("2", "<p>Second.</p>", replyTo: "1", replyAccount: "42", minute: 1),
            Status("1", "<p>First.</p>")));
        Assert.Equal(("1", "First.\n\nSecond.\n\nThird."), (entry.SourceId, entry.FullText));
    }

    [Theory]
    [InlineData("The site refused the request (401).")]
    [InlineData("The site refused the request (403).")]
    public async Task When_lookup_is_refused_the_accounts_own_feed_is_used(string refusal)
    {
        _web.Fail(Lookup, refusal).Serve("https://social.example/@someone.rss", Saved("mastodon.rss"));
        var entries = await Read();
        Assert.NotEmpty(entries);
        Assert.All(entries, e => { Assert.True(e.IsPost); Assert.NotNull(e.PostLink); Assert.NotEqual("", e.Title); });
    }

    [Fact]
    public async Task When_both_are_refused_it_is_a_failure()
    {
        _web.Fail(Lookup, "The site refused the request (401).").Fail("https://social.example/@someone.rss", "The site refused the request (403).");
        Assert.Contains("403", (await Assert.ThrowsAsync<FetchException>(Read)).Message);
    }

    // ---- Titles

    [Theory]
    [InlineData("One. Two.", "One.")]
    [InlineData("A question? Then more", "A question?")]
    [InlineData("First line\nsecond line", "First line")]
    [InlineData("Version 10.1 is out. Enjoy.", "Version 10.1 is out.")]
    [InlineData("No end here", "No end here")]
    [InlineData("The 3. of these is open now. Come in.", "The 3. of these is open now.")]
    [InlineData("Part II. is out today. More tomorrow.", "Part II. is out today.")]
    [InlineData("This is no. 5 of 10. Next one soon.", "This is no. 5 of 10.")]
    public async Task The_title_is_the_first_sentence(string text, string title) =>
        Assert.Equal(title, Assert.Single(await Bluesky(new { post = Post("1", text) })).Title);

    [Fact]
    public async Task A_long_first_sentence_is_shortened()
    {
        var title = Assert.Single(await Bluesky(new { post = Post("1", string.Concat(Enumerable.Repeat("word ", 60))) })).Title;
        Assert.InRange(title.Length, 50, 121);
        Assert.EndsWith("…", title);
    }
}
