using System.Net;
using YourFeed.Collector;
using YourFeed.Core;
using YourFeed.Core.Access;
using YourFeed.Core.Collecting;
using YourFeed.Core.Fetching;
using YourFeed.Core.Sources;
using YourFeed.Storage;
using YourFeed.Tests.Editing;
using YourFeed.Tests.Web;

namespace YourFeed.Tests.Collecting;

/// <summary>One run collects for everyone with access, each with their own sources and keys.</summary>
public sealed class EveryonesCommandsTests : IDisposable
{
    private const string Admin = "admin@example.com", Friend = "friend@example.com";
    private const string AdminKey = "sk-ant-api03-administrators-key-0000", FriendKey = "sk-ant-api03-friends-own-key-1234", FriendToken = "AAAAAAAAAAAAAAAAAAAAfriends-x-token-5678";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "yourfeed-test-" + Guid.NewGuid().ToString("n"));
    private readonly CollectingWorld _world = new();
    private readonly FakeClaude _claude = new();
    private readonly FakeClaudeKeys _keys;
    private readonly ISecretStore _secrets;
    private readonly StringWriter _output = new();

    public EveryonesCommandsTests()
    {
        _keys = new FakeClaudeKeys(_claude) { NeedsKey = true };
        _secrets = new FolderSecretStore(_folder);
        Access().ApproveAsync(Friend).Wait();
    }

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }

    private AccessDesk Access(string? administrator = Admin) => new(_world.Store, _secrets, _world.Clock, administrator);

    private Task<int> Run(params string[] args) => Run(Admin, args);

    private Task<int> Run(string? administrator, string[] args) =>
        new EveryonesCommands(_world.Store, _secrets, Access(administrator), _world.Web, _keys, _world.Clock, new LocalTime("Europe/Berlin"), _output).RunAsync(args);

    private IDocumentStore StoreOf(string email) => User.StoreOf(_world.Store, User.IdOf(email));

    private async Task Follow(string email, string address, string title)
    {
        await StoreOf(email).UpdateAsync<ChannelList>(Documents.Channels, l => new ChannelList([.. (l ?? ChannelList.Empty).Channels, new Channel(Channel.IdFor(ChannelKind.Feed, address), ChannelKind.Feed, address, title)]));
        _world.Web.Serve(address, Feeds.Rss((title, title, "Fri, 27 Nov 2026 10:00:00 GMT")));
    }

    private async Task<string[]> ItemsOf(string email)
    {
        var day = new DateOnly(2026, 11, 27);
        return [.. (await new ItemLog(StoreOf(email)).ReadAsync(day.AddDays(-7), day.AddDays(7))).Select(i => i.Title)];
    }

    private Task Save(string email, Service service, string key) => new KeysDesk(_secrets, User.IdOf(email), _keys).SaveAsync(service, key);

    [Fact]
    public async Task Everyone_gets_what_they_follow_and_nothing_else()
    {
        await Follow(Admin, "https://a.example/feed", "For the administrator");
        await Follow(Friend, "https://f.example/feed", "For the friend");

        Assert.Equal(0, await Run("run"));

        Assert.Equal(["For the administrator"], await ItemsOf(Admin));
        Assert.Equal(["For the friend"], await ItemsOf(Friend));
    }

    [Fact]
    public async Task Everyones_own_keys_are_used()
    {
        await Follow(Friend, "https://f.example/feed", "For the friend");
        await Save(Admin, Service.Claude, AdminKey);
        await Save(Friend, Service.Claude, FriendKey);
        await Save(Friend, Service.X, FriendToken);
        await new XDesk(StoreOf(Admin), _world.Clock).AddAsync("someone");
        await new XDesk(StoreOf(Friend), _world.Clock).AddAsync("someone");
        _world.Web.Serve("https://api.x.com/2/users/by?usernames=someone", """{"data":[{"id":"1","username":"someone"}]}""", "application/json");

        await Run("run");

        Assert.Equal([AdminKey, FriendKey], _keys.Opened);
        Assert.Equal([FriendToken], _world.Web.Requests.Where(r => r.Address.Host == "api.x.com").Select(r => r.Token).Distinct());
    }

    [Fact]
    public async Task A_failure_for_one_person_is_reported_and_the_others_still_get_theirs()
    {
        await Follow(Friend, "https://f.example/feed", "For the friend");
        await StoreOf(Admin).TryCreateAsync(Documents.Channels, "not a list of channels");

        Assert.Equal(70, await Run("run"));

        Assert.Equal(["For the friend"], await ItemsOf(Friend));
        Assert.Contains("failed", _output.ToString());
        Assert.DoesNotContain("@example.com", _output.ToString());
    }

    [Fact]
    public async Task Someone_who_was_removed_is_not_collected_for()
    {
        await Follow(Friend, "https://f.example/feed", "For the friend");
        await Access().RemoveAsync(Friend);
        await Run("run");
        Assert.Empty(await ItemsOf(Friend));
    }

    [Fact]
    public async Task Other_commands_are_for_the_administrator_or_a_named_person()
    {
        await Follow(Friend, "https://f.example/feed", "For the friend");
        Assert.Equal(0, await Run("report", "here"));
        Assert.Contains("0 of 0 channels", _output.ToString());
        Assert.Equal(0, await Run("--user", "FRIEND@example.com", "report", "here"));
        Assert.Contains("1 of 1 channels", _output.ToString());
    }

    [Fact]
    public async Task A_run_can_be_for_one_person()
    {
        await Follow(Admin, "https://a.example/feed", "For the administrator");
        await Follow(Friend, "https://f.example/feed", "For the friend");
        Assert.Equal(0, await Run("--user", Friend, "run"));
        Assert.Empty(await ItemsOf(Admin));
        Assert.Single(await ItemsOf(Friend));
    }

    [Theory]
    [InlineData("--user", "stranger@example.com", "run")]
    [InlineData("--user")]
    public async Task Someone_without_access_is_not_accepted(params string[] args) => Assert.Equal(64, await Run(args));

    [Fact]
    public async Task Without_an_administrator_other_commands_say_what_is_missing()
    {
        Assert.Equal(78, await Run(null, ["report", "here"]));
        Assert.Contains("Auth:AdminEmail", _output.ToString());
    }
}
