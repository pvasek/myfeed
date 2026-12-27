using System.Text.Json.Serialization;
using YourFeed.Core.Editing;
using YourFeed.Core.Sources;
using YourFeed.Storage;

namespace YourFeed.Core.Tuning;

[JsonConverter(typeof(JsonStringEnumConverter<Weight>))]
public enum Weight { Normal, Boost, Mute }

[JsonConverter(typeof(JsonStringEnumConverter<HowMuch>))]
public enum HowMuch { Normal, Less, More }

/// <summary>What the owner has set. Channels and people that aren't listed have no setting.</summary>
public sealed record Preferences
{
    public IReadOnlyDictionary<string, Weight> People { get; init; } = new Dictionary<string, Weight>();
    public IReadOnlyDictionary<string, Weight> Channels { get; init; } = new Dictionary<string, Weight>();
    public HowMuch HowMuch { get; init; }

    /// <summary>The most items of one person in a day.</summary>
    public int PerPerson { get; init; } = 5;

    /// <summary>The hour of the day, in the configured time zone, from which the day's edition is due.</summary>
    public int EditionHour { get; init; } = 6;

    [JsonIgnore]
    public int Ceiling => HowMuch switch { HowMuch.Less => 12, HowMuch.More => 50, _ => 25 };
}

/// <summary>What the owner's settings mean for an item. The nearest setting counts: the channel's, the person's, the topics'.</summary>
public sealed class Weights(Preferences preferences, IReadOnlyList<Topic> topics, ChannelDirectory directory)
{
    private readonly Dictionary<string, Weight> _topics = topics.ToDictionary(t => t.Id, t => t.Weight);

    public static async Task<Weights> LoadAsync(IDocumentStore store, ChannelDirectory directory, CancellationToken ct) => new(
        (await store.ReadAsync<Preferences>(Documents.Preferences, ct))?.Value ?? new Preferences(),
        ((await store.ReadAsync<TopicList>(Documents.Topics, ct))?.Value ?? TopicList.Empty).Topics, directory);

    public Weight Of(string channelId, Verdict verdict) => OfSource(channelId)?.Weight ?? OfTopics(verdict);

    /// <summary>The setting of a source and whose it is, when there is one.</summary>
    public (Weight Weight, bool IsChannels)? OfSource(string channelId) =>
        preferences.Channels.TryGetValue(channelId, out var channel) ? (channel, true)
        : preferences.People.TryGetValue(directory.PersonOf(channelId), out var person) ? (person, false) : null;

    /// <summary>Muted only when all topics are, and never for something that needs action.</summary>
    private Weight OfTopics(Verdict verdict)
    {
        var weights = verdict.Topics.Where(_topics.ContainsKey).Select(t => _topics[t]).ToList();
        if (weights.Contains(Weight.Boost)) return Weight.Boost;
        return weights.Count > 0 && weights.All(w => w == Weight.Mute) && !verdict.NeedsAction ? Weight.Mute : Weight.Normal;
    }
}
