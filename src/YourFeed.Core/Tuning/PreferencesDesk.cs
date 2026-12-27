using System.Text.Json;
using System.Text.RegularExpressions;
using YourFeed.Storage;

namespace YourFeed.Core.Tuning;

/// <summary>Changes to what the owner has set.</summary>
public sealed partial class PreferencesDesk(IDocumentStore store)
{
    public const int MostPerPerson = 100;

    public async Task<Preferences> GetAsync(CancellationToken ct = default) => (await store.ReadAsync<Preferences>(Documents.Preferences, ct))?.Value ?? new Preferences();

    /// <summary>Nothing removes the setting.</summary>
    public Task SetPersonAsync(string id, Weight? weight, CancellationToken ct = default) => ChangeAsync(p => p with { People = With(p.People, id, weight) }, ct);

    public Task SetChannelAsync(string id, Weight? weight, CancellationToken ct = default) => ChangeAsync(p => p with { Channels = With(p.Channels, id, weight) }, ct);

    public Task SetHowMuchAsync(HowMuch much, CancellationToken ct = default) => ChangeAsync(p => p with { HowMuch = much }, ct);

    public async Task<bool> SetEditionHourAsync(int hour, CancellationToken ct = default)
    {
        if (hour is < 0 or > 23) return false;
        await ChangeAsync(p => p with { EditionHour = hour }, ct);
        return true;
    }

    public async Task<bool> SetPerPersonAsync(int limit, CancellationToken ct = default)
    {
        if (limit is < 1 or > MostPerPerson) return false;
        await ChangeAsync(p => p with { PerPerson = limit }, ct);
        return true;
    }

    public async Task<IReadOnlyList<Topic>> TopicsAsync(CancellationToken ct = default) =>
        ((await store.ReadAsync<TopicList>(Documents.Topics, ct))?.Value ?? TopicList.Empty).Topics;

    /// <summary>The new topic's ID, or nothing when there is no name or the topic is there already.</summary>
    public async Task<string?> AddTopicAsync(string name, CancellationToken ct = default)
    {
        var clean = PlainText.Clean(name, 80);
        if (clean == "") return null;
        // The readable part helps the model, the rest keeps names such as C# and C++ apart.
        var id = (NotLetters().Replace(clean.ToLowerInvariant(), "-").Trim('-') + "-" + Hash.Of("topic", clean.ToLowerInvariant())[..6]).TrimStart('-');
        var isNew = false;
        await ChangeTopicsAsync(topics =>
        {
            isNew = topics.All(t => t.Id != id && !t.Name.Equals(clean, StringComparison.OrdinalIgnoreCase));
            return isNew ? [.. topics, new Topic(id, clean)] : topics;
        }, ct);
        return isNew ? id : null;
    }

    public async Task<bool> ChangeTopicAsync(string id, string name, Weight weight, CancellationToken ct = default)
    {
        var (clean, found) = (PlainText.Clean(name, 80), false);
        if (clean == "") return false;
        await ChangeTopicsAsync(topics =>
        {
            found = topics.Any(t => t.Id == id);
            return [.. topics.Select(t => t.Id == id ? t with { Name = clean, Weight = weight } : t)];
        }, ct);
        return found;
    }

    public async Task<bool> RemoveTopicAsync(string id, CancellationToken ct = default)
    {
        var found = false;
        await ChangeTopicsAsync(topics =>
        {
            found = topics.Any(t => t.Id == id);
            return [.. topics.Where(t => t.Id != id)];
        }, ct);
        return found;
    }

    /// <exception cref="FormatException">When the text isn't a list of topics. Nothing has been changed then.</exception>
    public async Task<int> ImportTopicsAsync(string json, CancellationToken ct = default)
    {
        List<Topic> starting;
        try
        {
            starting = [.. JsonDocument.Parse(json).RootElement.EnumerateArray().Select(t => new Topic(t.GetProperty("id").GetString()!, t.GetProperty("name").GetString()!)
            {
                Weight = Enum.TryParse<Weight>(t.GetProperty("weight").GetString(), ignoreCase: true, out var w) ? w : Weight.Normal,
            })];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new FormatException("The topics can't be read.", e);
        }
        var added = 0;
        await ChangeTopicsAsync(topics =>
        {
            var missing = starting.Where(s => topics.All(t => t.Id != s.Id)).ToList();
            added = missing.Count;
            return [.. topics, .. missing];
        }, ct);
        return added;
    }

    private static Dictionary<string, Weight> With(IReadOnlyDictionary<string, Weight> weights, string id, Weight? weight)
    {
        var next = new Dictionary<string, Weight>(weights);
        if (weight is { } w) next[id] = w;
        else next.Remove(id);
        return next;
    }

    private Task ChangeAsync(Func<Preferences, Preferences> change, CancellationToken ct) =>
        store.UpdateAsync<Preferences>(Documents.Preferences, p => change(p ?? new Preferences()), ct);

    private Task ChangeTopicsAsync(Func<IReadOnlyList<Topic>, IReadOnlyList<Topic>> change, CancellationToken ct) =>
        store.UpdateAsync<TopicList>(Documents.Topics, t => new TopicList(change((t ?? TopicList.Empty).Topics)), ct);

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotLetters();
}
