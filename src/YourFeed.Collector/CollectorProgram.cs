using Microsoft.Extensions.Configuration;
using YourFeed.Channels.Fetching;
using YourFeed.Claude;
using YourFeed.Core;
using YourFeed.Core.Access;
using YourFeed.Storage;

namespace YourFeed.Collector;

public static class CollectorProgram
{
    public static Task<int> Main(string[] args) => GuardAsync(() => RunAsync(args), Console.Error);

    /// <summary>A crash ends the program with a message and a failure, instead of an abort.</summary>
    public static async Task<int> GuardAsync(Func<Task<int>> run, TextWriter errors)
    {
        try { return await run(); }
        catch (Exception e)
        {
            await errors.WriteLineAsync(e.ToString());
            return 70;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var configuration = new ConfigurationBuilder().AddUserSecrets(typeof(CollectorProgram).Assembly, optional: true).AddEnvironmentVariables().Build();
        var (all, secrets, clock) = (DocumentStores.Open(configuration), SecretStores.Open(configuration), TimeProvider.System);
        using var web = new SafeFetcher();
        return await new EveryonesCommands(all, secrets, new AccessDesk(all, secrets, clock, configuration["Auth:AdminEmail"]), web, new ClaudeKeys(), clock,
            new LocalTime(configuration["TimeZone"]), Console.Out, Console.In).RunAsync(args);
    }
}
