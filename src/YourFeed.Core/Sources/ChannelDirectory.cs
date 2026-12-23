using YourFeed.Storage;

namespace YourFeed.Core.Sources;

/// <summary>Names of channels, and whose they are. Channels on X aren't stored, but follow from the people.</summary>
public sealed class ChannelDirectory
{
    private readonly Dictionary<string, (string Name, string Person)> _channels = [];
    private readonly Dictionary<string, string> _people = [];

    public static async Task<ChannelDirectory> LoadAsync(IDocumentStore store, CancellationToken ct = default)
    {
        var directory = new ChannelDirectory();
        foreach (var c in ((await store.ReadAsync<ChannelList>(Documents.Channels, ct))?.Value ?? ChannelList.Empty).Channels)
            directory._channels[c.Id] = (c.Title, c.PersonId ?? c.Id);
        foreach (var p in ((await store.ReadAsync<PeopleList>(Documents.People, ct))?.Value ?? PeopleList.Empty).People)
        {
            directory._people[p.Id] = p.Name;
            foreach (var c in new[] { NitterChannel.For(p), XChannel.For(p) }.OfType<Channel>()) directory._channels[c.Id] = (c.Title, p.Id);
        }
        return directory;
    }

    public string NameOf(string channelId) => _channels.TryGetValue(channelId, out var c) ? c.Name : "";

    /// <summary>The person's name, or the channel's when it is nobody's.</summary>
    public string PersonNameOf(string channelId) => _people.GetValueOrDefault(PersonOf(channelId)) ?? NameOf(channelId);

    /// <summary>Equal for all channels of one person. A channel of nobody stands for itself.</summary>
    public string PersonOf(string channelId) => _channels.TryGetValue(channelId, out var c) ? c.Person : channelId;
}

public static class NitterChannel
{
    public static Channel? For(Person person) => XChannel.For(person, ChannelKind.Nitter);
}

public static class XChannel
{
    /// <summary>Nothing for a person without a proper X handle. What a handle may contain is known, so it can't lead anywhere else.</summary>
    public static Channel? For(Person person, ChannelKind kind = ChannelKind.X)
    {
        if (person.XHandle is not { Length: > 0 and <= 15 } handle || !handle.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return null;
        var address = "https://x.com/" + handle;
        return new Channel(Channel.IdFor(kind, address.ToLowerInvariant()), kind, address, person.Name + " · X") { PersonId = person.Id };
    }
}
