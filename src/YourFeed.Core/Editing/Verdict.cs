using System.Text.Json.Serialization;
using YourFeed.Storage;

namespace YourFeed.Core.Editing;

[JsonConverter(typeof(JsonStringEnumConverter<ItemKind>))]
public enum ItemKind { Article, Release, Podcast, Post, Advisory }

/// <summary>What screening decided about an item. The record's ID is the item's.</summary>
public sealed record Verdict(string Id, bool Keep, string Reason, IReadOnlyList<string> Topics, ItemKind Kind, bool NeedsAction) : ILogRecord
{
    /// <summary>The kinds of reasons for leaving something out.</summary>
    public static readonly string[] Categories = ["marketing", "event", "hiring", "minor", "links", "off-topic", "other"];

    public string Category { get; init; } = "other";

    public static Verdict NotScreened(string itemId) => new(itemId, true, "Not screened", [], ItemKind.Article, false);
}

/// <summary>Verdicts, one log per day of collection of their item. The latest verdict on an item wins.</summary>
public sealed class VerdictLog(IDocumentStore store)
{
    public Task AppendAsync(IReadOnlyCollection<Verdict> verdicts, DateOnly collected, CancellationToken ct = default) =>
        verdicts.Count == 0 ? Task.CompletedTask : store.AppendAsync(Documents.Verdicts(collected), verdicts, ct);

    public async Task<IReadOnlyList<Verdict>> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var byId = new OrderedDictionary<string, Verdict>();
        foreach (var name in await store.ListAsync(Documents.VerdictsFolder, ct))
        {
            if (Documents.VerdictsDay(name) is not { } day || day < from || day > to) continue;
            foreach (var verdict in await store.ReadLogAsync<Verdict>(name, ct)) byId[verdict.Id] = verdict;
        }
        return [.. byId.Values];
    }
}
