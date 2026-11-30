namespace YourFeed.Core.Asking;

/// <summary>Used when no key is configured. Everything that can do without Claude still works.</summary>
public sealed class NoClaude : IClaudeApi
{
    public IAsyncEnumerable<ClaudePart> StreamAsync(ClaudeCall call, CancellationToken ct = default) => throw new ClaudeFailedException("No Claude key is configured.");

    public Task<ClaudeReply> SendAsync(ClaudeCall call, CancellationToken ct = default) => throw new ClaudeFailedException("No Claude key is configured.");
}
