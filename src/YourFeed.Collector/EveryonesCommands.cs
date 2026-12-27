using YourFeed.Core;
using YourFeed.Core.Access;
using YourFeed.Core.Asking;
using YourFeed.Core.Fetching;
using YourFeed.Storage;

namespace YourFeed.Collector;

/// <summary>Runs the commands for the people with access, each with their own part of the storage and their own keys.</summary>
/// <param name="all">The whole storage.</param>
public sealed class EveryonesCommands(
    IDocumentStore all, ISecretStore secrets, AccessDesk access, IWebFetcher web, IClaudeKeys claude, TimeProvider clock, LocalTime local, TextWriter output, TextReader? input = null)
{
    private const int Usage = 64, Crashed = 70, NotSetUp = 78;

    public async Task<int> RunAsync(string[] args, CancellationToken ct = default)
    {
        var everyone = await access.EveryoneAsync(ct);
        if (args is ["--user", ..])
        {
            var named = args.Length < 2 ? null : everyone.FirstOrDefault(e => User.IdOf(e) == User.IdOf(args[1]));
            if (named is not null) return await ForAsync(named, args[2..], ct);
            await output.WriteLineAsync("Give the address of someone with access: --user <address> <command>");
            return Usage;
        }
        if (args is ["run"]) return await RunForAllAsync(everyone, ct);
        if (access.Administrator is { } administrator) return await ForAsync(administrator, args, ct);
        await output.WriteLineAsync("Set Auth:AdminEmail to the administrator's address.");
        return NotSetUp;
    }

    /// <summary>One after the other. No address is printed, because the output is kept in a log.</summary>
    private async Task<int> RunForAllAsync(IReadOnlyList<string> everyone, CancellationToken ct)
    {
        var result = 0;
        foreach (var (i, email) in everyone.Index())
        {
            var who = $"Feed {i + 1} of {everyone.Count}";
            try
            {
                await output.WriteLineAsync($"{who}:");
                var code = await ForAsync(email, ["run"], ct);
                if (code != 0) result = code;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                await output.WriteLineAsync($"{who} failed: {e}");
                result = Crashed;
            }
        }
        return result;
    }

    private async Task<int> ForAsync(string email, string[] args, CancellationToken ct)
    {
        var id = User.IdOf(email);
        var keys = new KeysDesk(secrets, id, claude);
        return await new Commands(User.StoreOf(all, id), web, claude.Open(await keys.ReadAsync(Service.Claude, ct)), clock, local, output, input,
            await keys.ReadAsync(Service.X, ct)).RunAsync(args, ct);
    }
}
