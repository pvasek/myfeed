using System.Text.RegularExpressions;
using YourFeed.Storage;

namespace YourFeed.Core.Tuning;

/// <param name="IsMine">The owner has worded it, and it isn't changed any more.</param>
public sealed record LearnedSentence(string Id, string Text, bool IsMine);

/// <summary>What was learned from what the reader does. Deleted sentences are remembered, so that they don't come back.</summary>
public sealed record Learned(IReadOnlyList<LearnedSentence> Sentences, IReadOnlyList<string> Deleted, DateTimeOffset? LastRun)
{
    public const int MaxSentences = 15;
    public const int MaxLength = 160;

    public static readonly Learned Empty = new([], [], null);
}

public sealed partial class LearnedDesk(IDocumentStore store)
{
    public async Task<IReadOnlyList<LearnedSentence>> SentencesAsync(CancellationToken ct = default) =>
        ((await store.ReadAsync<Learned>(Documents.Learned, ct))?.Value ?? Learned.Empty).Sentences;

    public async Task<bool> EditAsync(string id, string text, CancellationToken ct = default)
    {
        var clean = PlainText.Clean(text, Learned.MaxLength);
        return clean != "" && await ChangeAsync(id, s => s with { Text = clean, IsMine = true }, ct);
    }

    public Task<bool> DeleteAsync(string id, CancellationToken ct = default) => ChangeAsync(id, _ => null, ct);

    /// <summary>The same for sentences that differ only in case, spaces and punctuation.</summary>
    public static string Key(string text) => NotLetters().Replace(text.ToLowerInvariant(), " ").Trim();

    private async Task<bool> ChangeAsync(string id, Func<LearnedSentence, LearnedSentence?> change, CancellationToken ct)
    {
        var found = false;
        await store.UpdateAsync<Learned>(Documents.Learned, current =>
        {
            current ??= Learned.Empty;
            var old = current.Sentences.FirstOrDefault(s => s.Id == id);
            found = old is not null;
            // What it said before doesn't come back beside what it says now.
            return old is null ? current : current with
            {
                Sentences = [.. current.Sentences.Select(s => s.Id == id ? change(s) : s).OfType<LearnedSentence>()],
                Deleted = [.. current.Deleted.Append(old.Text).Distinct()],
            };
        }, ct);
        return found;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NotLetters();
}
