using YourFeed.Core.Asking;
using YourFeed.Storage;

namespace YourFeed.Core.Access;

/// <summary>What everyone pays for with a key of their own.</summary>
public enum Service { Claude, X }

/// <param name="Ending">The last characters, enough to tell which key it is.</param>
public sealed record SavedKey(string Ending);

/// <summary>One person's own keys. They go in and are used, but never come out again.</summary>
public sealed class KeysDesk(ISecretStore secrets, string userId, IClaudeKeys claude)
{
    private const int Shortest = 30, Longest = 500, Shown = 4;
    private const string ClaudeStart = "sk-ant-";

    public Task<string?> ReadAsync(Service service, CancellationToken ct = default) => secrets.ReadAsync(NameOf(userId, service), ct);

    public async Task<SavedKey?> FindAsync(Service service, CancellationToken ct = default) => await ReadAsync(service, ct) is { } key ? new SavedKey(key[^Shown..]) : null;

    /// <summary>Saves a key unless something is wrong with it. Returns what that is.</summary>
    public async Task<string?> SaveAsync(Service service, string typed, CancellationToken ct = default)
    {
        var key = typed.Trim();
        var isClaude = key.StartsWith(ClaudeStart, StringComparison.Ordinal);
        if (key.Length is < Shortest or > Longest || key.Any(c => c is <= ' ' or > '~') || isClaude != (service == Service.Claude))
            return service == Service.Claude ? $"That is not a Claude API key. It starts with {ClaudeStart} and has no spaces." : "That is not a bearer token from X.";
        if (service == Service.Claude && !await claude.AcceptsAsync(key, ct)) return "Anthropic refuses this key. Copy it again, or create a new one.";
        await secrets.WriteAsync(NameOf(userId, service), key, ct);
        return null;
    }

    public Task RemoveAsync(Service service, CancellationToken ct = default) => secrets.DeleteAsync(NameOf(userId, service), ct);

    /// <summary>For someone who no longer has access.</summary>
    public static async Task ForgetAsync(ISecretStore secrets, string userId, CancellationToken ct = default)
    {
        foreach (var service in Enum.GetValues<Service>()) await secrets.DeleteAsync(NameOf(userId, service), ct);
    }

    private static string NameOf(string userId, Service service) => $"user-{userId}-{service.ToString().ToLowerInvariant()}";
}
