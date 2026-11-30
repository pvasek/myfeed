namespace YourFeed.Core;

/// <summary>Entries of a channel that were collected or deliberately skipped, with the last time the channel listed them.</summary>
public sealed record SeenList(IReadOnlyDictionary<string, DateTimeOffset> LastListed);
