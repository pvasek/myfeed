using System.Text.Json.Serialization;

namespace YourFeed.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ChannelKind>))]
public enum ChannelKind { Feed, Bluesky, Mastodon, Site, Digest, Nitter, X }

/// <summary>
/// Active channels are read. The app puts one aside as dormant when it no longer works, looks at it once a month, and brings
/// it back by itself. Archived and removed are the reader's own decisions. All stay known, so that their items keep their names.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChannelState>))]
public enum ChannelState { Active, Dormant, Archived, Removed }

/// <summary>One place the app can read.</summary>
public sealed record Channel(string Id, ChannelKind Kind, string Address, string Title)
{
    public IReadOnlyList<string> Labels { get; init; } = [];
    public ChannelState State { get; init; }
    public string? PersonId { get; init; }

    /// <summary>A newsletter whose issues point to what others wrote.</summary>
    public bool IsDigest { get; init; }

    /// <summary>Someone else copies the person's posts here.</summary>
    public bool IsMirror { get; init; }

    /// <summary>The same for every way of writing the same address.</summary>
    public static string IdFor(ChannelKind kind, string address) => Hash.Of(kind.ToString(), WebAddress.Key(address));
}

public sealed record ChannelList(IReadOnlyList<Channel> Channels)
{
    public static readonly ChannelList Empty = new([]);

    /// <summary>The channel with an address, however it is written, and also when it has moved there.</summary>
    public Channel? Find(ChannelKind kind, string address)
    {
        var (id, key) = (Channel.IdFor(kind, address), WebAddress.Key(address));
        return Channels.FirstOrDefault(c => c.Id == id) ?? Channels.FirstOrDefault(c => c.Kind == kind && WebAddress.Key(c.Address) == key);
    }
}
