using Azure.Identity;
using Microsoft.Extensions.Configuration;
using YourFeed.Channels.Fetching;
using YourFeed.Channels.Social;
using YourFeed.Claude;
using YourFeed.Core;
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
        var builder = new ConfigurationBuilder().AddUserSecrets(typeof(CollectorProgram).Assembly, optional: true).AddEnvironmentVariables();
        if (builder.Build()["KeyVault"] is { Length: > 0 } vault) builder.AddAzureKeyVault(new Uri(vault), new DefaultAzureCredential());
        var configuration = builder.Build();

        using var web = new SafeFetcher();
        var claude = ClaudeApi.Open(configuration);
        return await new Commands(DocumentStores.Open(configuration), web, claude, TimeProvider.System, new LocalTime(configuration["TimeZone"]), Console.Out, Console.In, XReader.TokenOf(configuration["X:BearerToken"])).RunAsync(args);
    }
}
