namespace YourFeed.Core;

/// <summary>How the latest collection went. Channels that were waiting don't count.</summary>
public sealed record RunSummary(DateTimeOffset Finished, int NewItems, int Channels, int Failed);
