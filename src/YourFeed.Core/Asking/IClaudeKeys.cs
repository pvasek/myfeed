using System.Runtime.CompilerServices;
using YourFeed.Core.Access;

namespace YourFeed.Core.Asking;

/// <summary>Claude with somebody's key.</summary>
public interface IClaudeKeys
{
    /// <summary>Without a key every call fails with a message that says what to do.</summary>
    IClaudeApi Open(string? key);

    /// <summary>False only when the key is refused, not when nobody answers. Costs nothing.</summary>
    Task<bool> AcceptsAsync(string key, CancellationToken ct = default);
}

/// <summary>Claude with one person's own key. It is looked up for every call, so a new one counts at once.</summary>
public sealed class OwnClaude(IClaudeKeys claude, KeysDesk keys) : IClaudeApi
{
    public async Task<ClaudeReply> SendAsync(ClaudeCall call, CancellationToken ct = default) => await (await OpenAsync(ct)).SendAsync(call, ct);

    public async IAsyncEnumerable<ClaudePart> StreamAsync(ClaudeCall call, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var part in (await OpenAsync(ct)).StreamAsync(call, ct)) yield return part;
    }

    private async Task<IClaudeApi> OpenAsync(CancellationToken ct) => claude.Open(await keys.ReadAsync(Service.Claude, ct));
}
