using System.Net;
using System.Text.RegularExpressions;
using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;

namespace YourFeed.Storage;

/// <summary>Secrets by name. Names are letters, digits and hyphens. They are never kept among the documents.</summary>
public interface ISecretStore
{
    Task<string?> ReadAsync(string name, CancellationToken ct = default);

    Task WriteAsync(string name, string value, CancellationToken ct = default);

    Task DeleteAsync(string name, CancellationToken ct = default);
}

public static partial class SecretStores
{
    /// <summary>Key Vault (<c>KeyVault</c>, its address), or a folder beside the local data.</summary>
    public static ISecretStore Open(IConfiguration configuration) =>
        configuration["KeyVault"] is { Length: > 0 } vault ? new VaultSecretStore(new SecretClient(new Uri(vault), new DefaultAzureCredential()))
        : configuration["Storage:Folder"] is { Length: > 0 } data ? new FolderSecretStore(Path.TrimEndingDirectorySeparator(data) + "-keys")
        : throw new InvalidOperationException("Set KeyVault, or Storage:Folder on the laptop.");

    internal static string Check(string name) => Allowed().IsMatch(name) ? name : throw new ArgumentException($"Not a name for a secret: '{name}'", nameof(name));

    [GeneratedRegex(@"^[A-Za-z0-9-]{1,127}\z")]
    private static partial Regex Allowed();
}

/// <summary>One file for each secret, readable only by the account of the computer that runs the app.</summary>
public sealed class FolderSecretStore(string folder) : ISecretStore
{
    private const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public async Task<string?> ReadAsync(string name, CancellationToken ct = default)
    {
        var path = PathOf(name);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, ct) : null;
    }

    public async Task WriteAsync(string name, string value, CancellationToken ct = default)
    {
        var path = PathOf(name);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, Owner | UnixFileMode.UserExecute);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = Owner;
        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("n") + ".tmp");
        await using (var file = new StreamWriter(temporary, options)) await file.WriteAsync(value.AsMemory(), ct);
        File.Move(temporary, path, overwrite: true);
    }

    public Task DeleteAsync(string name, CancellationToken ct = default)
    {
        var path = PathOf(name);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    private string PathOf(string name) => Path.Combine(folder, SecretStores.Check(name));
}

public sealed class VaultSecretStore(SecretClient vault) : ISecretStore
{
    private const int MostTries = 10;

    public async Task<string?> ReadAsync(string name, CancellationToken ct = default)
    {
        try { return (await vault.GetSecretAsync(SecretStores.Check(name), cancellationToken: ct)).Value.Value; }
        catch (RequestFailedException e) when (e.Status == (int)HttpStatusCode.NotFound) { return null; }
    }

    public async Task WriteAsync(string name, string value, CancellationToken ct = default)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                await vault.SetSecretAsync(SecretStores.Check(name), value, ct);
                return;
            }
            catch (RequestFailedException e) when (e.Status == (int)HttpStatusCode.Conflict && tries < MostTries)
            {
                // The name is taken while an earlier deletion is still going on, or was cut off halfway.
                try { await PurgeAsync(name, ct); }
                catch (RequestFailedException p) when (p.Status == (int)HttpStatusCode.Conflict) { }
                if (tries > 1) await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
    }

    /// <summary>The vault would keep a deleted secret for weeks, so it is purged too.</summary>
    public async Task DeleteAsync(string name, CancellationToken ct = default)
    {
        try { await (await vault.StartDeleteSecretAsync(SecretStores.Check(name), ct)).WaitForCompletionAsync(ct); }
        catch (RequestFailedException e) when (e.Status == (int)HttpStatusCode.NotFound) { }
        await PurgeAsync(name, ct);
    }

    private async Task PurgeAsync(string name, CancellationToken ct)
    {
        try { await vault.PurgeDeletedSecretAsync(name, ct); }
        catch (RequestFailedException e) when (e.Status == (int)HttpStatusCode.NotFound) { }
    }
}
