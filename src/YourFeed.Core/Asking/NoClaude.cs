namespace YourFeed.Core.Asking;

/// <summary>Used when no key is configured. Everything that can do without Claude still works.</summary>
public sealed class NoClaude : IClaudeApi
{
    private const string Reason = "There is no Claude key yet. Add yours in Settings.";

    public IAsyncEnumerable<ClaudePart> StreamAsync(ClaudeCall call, CancellationToken ct = default) => throw new ClaudeFailedException(Reason);

    public Task<ClaudeReply> SendAsync(ClaudeCall call, CancellationToken ct = default) => throw new ClaudeFailedException(Reason);
}
