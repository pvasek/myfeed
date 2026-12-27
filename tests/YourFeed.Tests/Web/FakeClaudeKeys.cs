using System.Collections.Concurrent;
using YourFeed.Core.Asking;
using YourFeed.Tests.Editing;

namespace YourFeed.Tests.Web;

/// <summary>Any key opens the same stand-in for Claude, and what was used is remembered.</summary>
public sealed class FakeClaudeKeys(FakeClaude claude) : IClaudeKeys
{
    /// <summary>Most tests are not about keys, so they do without one.</summary>
    public bool NeedsKey { get; set; }

    public HashSet<string> Refused { get; } = [];

    public ConcurrentQueue<string> Opened { get; } = new();

    public IClaudeApi Open(string? key)
    {
        if (key is not null) Opened.Enqueue(key);
        return key is null && NeedsKey ? new NoClaude() : claude;
    }

    public Task<bool> AcceptsAsync(string key, CancellationToken ct = default) => Task.FromResult(!Refused.Contains(key));
}
