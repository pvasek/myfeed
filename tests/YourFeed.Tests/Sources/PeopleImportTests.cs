using YourFeed.Collector;
using YourFeed.Core;
using YourFeed.Core.Sources;
using YourFeed.Storage;
using YourFeed.Tests.Collecting;
using YourFeed.Tests.Editing;

namespace YourFeed.Tests.Sources;

public sealed class PeopleImportTests : IDisposable
{
    private const string Header = "x_handle,bluesky,mastodon,x_mirror,feed,active_channels,digest_mention,x_originals_per_day,x_last_post\n";
    private readonly CollectingWorld _world = new();
    private readonly string _seed = Directory.CreateTempSubdirectory("yourfeed-seed-").FullName;
    private readonly StringWriter _output = new();

    private async Task<int> Import(string rows, string? rejected = null, string? opml = null)
    {
        File.WriteAllText(Path.Combine(_seed, "x-handles.csv"), Header + rows);
        if (rejected is not null) File.WriteAllText(Path.Combine(_seed, "rejected-matches.csv"), "x_handle,platform,where\n" + rejected);
        if (opml is not null) File.WriteAllText(Path.Combine(_seed, "subscriptions.opml"), $"<opml><body>{opml}</body></opml>");
        return await new Commands(_world.Store, _world.Web, new FakeClaude(), _world.Clock, new LocalTime("UTC"), _output).RunAsync(["import", _seed]);
    }

    private async Task<IReadOnlyList<Channel>> Channels() => (await _world.Store.ReadAsync<ChannelList>(Documents.Channels))?.Value.Channels ?? [];
    private async Task<IReadOnlyList<Person>> People() => (await _world.Store.ReadAsync<PeopleList>(Documents.People))?.Value.People ?? [];
    private async Task<SourcesPage> Page() => await new SourcesDesk(_world.Store, _world.Clock).PageAsync();

    [Fact]
    public async Task A_handle_becomes_a_person_with_its_channels()
    {
        Assert.Equal(0, await Import(
            "someone,\"someone.example (3 posts/30d, last 2026-11-20)\",\"@someone@social.example (last 2026-11-21)\",,\"https://someone.example/feed.xml (last 2026-11-19, 2/30d)\",bluesky mastodon feed,,1.0,2026-11-25\n"));

        var person = Assert.Single(await People());
        Assert.Equal(("someone", "someone"), (person.XHandle, person.Name));
        Assert.Equal([
            (ChannelKind.Bluesky, "https://bsky.app/profile/someone.example"),
            (ChannelKind.Mastodon, "https://social.example/@someone"),
            (ChannelKind.Feed, "https://someone.example/feed.xml")], (await Channels()).Select(c => (c.Kind, c.Address)));
        Assert.All(await Channels(), c => Assert.Equal((person.Id, ChannelState.Active), (c.PersonId, c.State)));
    }

    [Fact]
    public async Task Channels_that_were_not_active_are_kept_on_file_and_not_read()
    {
        await Import("someone,\"someone.example (0 posts/30d, last 2023-05-27)\",,,,,,0.0,\n");
        Assert.Equal(ChannelState.Dormant, Assert.Single(await Channels()).State);
        await _world.Collect();
        Assert.Empty(_world.Web.Requests);
    }

    [Fact]
    public async Task A_mirror_is_marked_as_one()
    {
        await Import("someone,,,someone.xmirror.example (unofficial X mirror),,mirror,,,\nother,,,other.bridge.example (bridge) (unofficial X mirror),,mirror,,,\n");
        Assert.Equal(["https://bsky.app/profile/someone.xmirror.example", "https://bsky.app/profile/other.bridge.example"], (await Channels()).Select(c => c.Address));
        Assert.All(await Channels(), c => Assert.True(c.IsMirror));
    }

    [Fact]
    public async Task A_handle_without_channels_is_a_person_who_is_not_covered()
    {
        await Import("alone,,,,,,,1.0,2026-11-25\ncovered,\"c.example (1 posts/30d, last 2026-11-20)\",,,,bluesky,,,\ndormant,\"d.example (0 posts/30d, last 2023-01-01)\",,,,,,,\n");
        var page = await Page();
        Assert.Equal((1, 2), (page.Covered, page.NotCovered));
        Assert.Equal(["alone", "dormant"], page.People.Where(p => !p.IsCovered).Select(p => p.Person.Name));
    }

    [Theory]
    [InlineData(29, true)]
    [InlineData(31, false)]
    public async Task A_person_whose_channel_has_posted_nothing_for_thirty_days_is_not_covered(int days, bool covered)
    {
        await Import("someone,,,,\"https://someone.example/feed (last 2026-11-19, 2/30d)\",feed,,,\n");
        var id = (await Channels()).Single().Id;
        await _world.Store.UpdateAsync<HealthList>(Documents.Health, _ => new HealthList(new Dictionary<string, ChannelHealth>
            { [id] = new() { NewestEntry = _world.Clock.GetUtcNow().AddDays(-days) } }));

        Assert.Equal(covered, (await Page()).People.Single().IsCovered);
    }

    [Fact]
    public async Task A_feed_imported_before_is_attached_to_its_person_and_stays_one_channel()
    {
        await Import("someone,,,,\"https://someone.example/feed (last 2026-11-19, 2/30d) · already followed\",feed,,,\n",
            opml: "<outline text=\"Blogs\"><outline title=\"Someone's blog\" xmlUrl=\"http://someone.example/feed/\"/></outline>");

        var channel = Assert.Single(await Channels());
        Assert.Equal(("Someone's blog", (await People()).Single().Id), (channel.Title, channel.PersonId));
        Assert.Equal(["Blogs"], channel.Labels);
    }

    [Fact]
    public async Task One_feed_of_two_people_is_one_channel()
    {
        await Import("one,,,,\"https://shared.example/feed (last 2026-11-19, 2/30d)\",feed,,,\ntwo,,,,\"https://shared.example/feed (last 2026-11-19, 2/30d)\",feed,,,\n");
        Assert.Single(await Channels());
        Assert.Equal(2, (await People()).Count);
    }

    [Fact]
    public async Task Importing_twice_adds_nothing_and_undoes_nothing()
    {
        const string rows = "someone,\"someone.example (3 posts/30d, last 2026-11-20)\",,,,bluesky,,,\n";
        await Import(rows);
        await new SourcesDesk(_world.Store, _world.Clock).RemoveAsync((await Channels()).Single().Id);
        await Import(rows);

        Assert.Equal(ChannelState.Removed, Assert.Single(await Channels()).State);
        Assert.Single(await People());
    }

    [Fact]
    public async Task Rejected_matches_are_recorded()
    {
        await Import("someone,,,,,,,,\n", rejected: "someone,bluesky,\nsomeone,mastodon,social.example\n");
        var rejections = (await _world.Store.ReadAsync<Rejections>(Documents.Rejections))!.Value;
        Assert.True(rejections.Has("SomeOne", ChannelKind.Bluesky, "https://bsky.app/profile/anything.example"));
        Assert.True(rejections.Has("someone", ChannelKind.Mastodon, "https://social.example/@someone"));
        Assert.False(rejections.Has("someone", ChannelKind.Mastodon, "https://other.example/@someone"));
        Assert.False(rejections.Has("someone", ChannelKind.Feed, "https://someone.example/feed"));
    }

    [Fact]
    public async Task A_damaged_table_changes_nothing()
    {
        File.WriteAllText(Path.Combine(_seed, "x-handles.csv"), "something,else\n1,2\n");
        var code = await new Commands(_world.Store, _world.Web, new FakeClaude(), _world.Clock, new LocalTime("UTC"), _output).RunAsync(["import", _seed]);
        Assert.Equal(65, code);
        Assert.Empty(await People());
    }

    [Fact]
    public async Task An_address_that_makes_no_sense_is_skipped()
    {
        await Import("someone,\"not a handle (3 posts/30d, last 2026-11-20)\",\"nonsense (last 2026-11-21)\",,\"ftp://x (last 2026-11-19, 2/30d)\",bluesky mastodon feed,,,\n");
        Assert.Empty(await Channels());
        Assert.Single(await People());
    }

    public void Dispose()
    {
        _world.Dispose();
        Directory.Delete(_seed, recursive: true);
    }

    [Fact]
    public async Task The_resolver_can_be_compared_with_the_checked_table_without_saving_anything()
    {
        File.WriteAllText(Path.Combine(_seed, "x-handles.csv"), Header
            + "found,\"found.bsky.social (3 posts/30d, last 2026-11-20)\",,,,bluesky,,,\nmissed,\"elsewhere.example (3 posts/30d, last 2026-11-20)\",,,,bluesky,,,\nwrong,,,,,,,,\n");
        File.WriteAllText(Path.Combine(_seed, "rejected-matches.csv"), "x_handle,platform,where\nwrong,bluesky,\n");
        foreach (var handle in new[] { "found", "wrong" })
        {
            var account = handle + ".bsky.social";
            _world.Web.Serve($"https://public.api.bsky.app/xrpc/app.bsky.actor.getProfile?actor={account}", $"{{\"handle\":\"{account}\"}}", "application/json");
            _world.Web.Serve($"https://public.api.bsky.app/xrpc/app.bsky.feed.getAuthorFeed?actor={account}&limit=50&filter=posts_and_author_threads",
                $"{{\"feed\":[{{\"post\":{{\"uri\":\"at://did:x/app.bsky.feed.post/1\",\"author\":{{\"did\":\"did:x\",\"handle\":\"{account}\"}},\"record\":{{\"text\":\"Hi.\",\"createdAt\":\"2026-11-20T10:00:00Z\"}}}}}}]}}", "application/json");
        }
        Assert.Equal(0, await new Commands(_world.Store, _world.Web, new FakeClaude(), _world.Clock, new LocalTime("UTC"), _output).RunAsync(["check-resolver", _seed]));

        Assert.Contains("Confirmed channels found again: 1 of 2.", _output.ToString());
        Assert.Contains("Rejected matches suggested: 1 (0 with strong evidence).", _output.ToString());
        Assert.Contains("Rejected, but suggested for wrong: https://bsky.app/profile/wrong.bsky.social", _output.ToString());
        Assert.Contains("Not found for missed: https://bsky.app/profile/elsewhere.example", _output.ToString());
        Assert.Empty(await _world.Store.ListAsync(""));
    }
}
