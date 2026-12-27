using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;
using YourFeed.Storage;

namespace YourFeed.Tests.Storage;

/// <summary>What every place for secrets guarantees.</summary>
public abstract class SecretStoreTests
{
    protected abstract ISecretStore Secrets { get; }

    [Fact]
    public async Task A_secret_is_kept_replaced_and_deleted()
    {
        Assert.Null(await Secrets.ReadAsync("user-a-claude"));
        await Secrets.WriteAsync("user-a-claude", "first");
        await Secrets.WriteAsync("user-a-claude", "second");
        await Secrets.WriteAsync("user-b-claude", "another");
        Assert.Equal("second", await Secrets.ReadAsync("user-a-claude"));

        await Secrets.DeleteAsync("user-a-claude");
        Assert.Null(await Secrets.ReadAsync("user-a-claude"));
        Assert.Equal("another", await Secrets.ReadAsync("user-b-claude"));
    }

    [Fact]
    public async Task A_deleted_secret_can_be_set_again()
    {
        await Secrets.WriteAsync("user-a-x", "first");
        await Secrets.DeleteAsync("user-a-x");
        await Secrets.WriteAsync("user-a-x", "second");
        Assert.Equal("second", await Secrets.ReadAsync("user-a-x"));
    }

    [Fact]
    public Task Deleting_what_is_not_there_is_fine() => Secrets.DeleteAsync("user-a-claude");

    [Theory]
    [InlineData("../user")]
    [InlineData("user/a")]
    [InlineData("user_a")]
    [InlineData("")]
    public async Task Only_plain_names_are_accepted(string name)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Secrets.ReadAsync(name));
        await Assert.ThrowsAsync<ArgumentException>(() => Secrets.WriteAsync(name, "x"));
        await Assert.ThrowsAsync<ArgumentException>(() => Secrets.DeleteAsync(name));
    }
}

public sealed class FolderSecretStoreTests : SecretStoreTests, IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "yourfeed-test-" + Guid.NewGuid().ToString("n"));

    protected override ISecretStore Secrets => new FolderSecretStore(_folder);

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }

    [Fact]
    public async Task Only_the_owner_of_the_computer_account_can_read_the_files()
    {
        if (OperatingSystem.IsWindows()) return;
        await Secrets.WriteAsync("user-a-claude", "first");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Directory.GetFiles(_folder).Single()));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_folder));
    }
}

/// <summary>The real client of Key Vault against a stand-in that, like the vault, keeps a deleted secret's name taken until it is purged.</summary>
public sealed class VaultSecretStoreTests : SecretStoreTests
{
    private readonly Vault _vault = new();

    protected override ISecretStore Secrets => new VaultSecretStore(new SecretClient(new Uri("https://vault.example"), new NoCredential(),
        new SecretClientOptions { Transport = new HttpClientTransport(new HttpClient(_vault)), DisableChallengeResourceVerification = true, Retry = { MaxRetries = 0 } }));

    [Fact]
    public async Task A_deleted_secret_is_really_gone()
    {
        await Secrets.WriteAsync("user-a-claude", "first");
        await Secrets.DeleteAsync("user-a-claude");
        Assert.Empty(_vault.Deleted);
    }

    [Fact]
    public async Task A_name_left_taken_by_a_broken_off_deletion_is_freed()
    {
        _vault.Deleted.Add("user-a-claude");
        await Secrets.WriteAsync("user-a-claude", "first");
        Assert.Equal("first", await Secrets.ReadAsync("user-a-claude"));
    }

    [Fact]
    public async Task A_failing_vault_is_not_mistaken_for_a_missing_secret()
    {
        _vault.IsDown = true;
        await Assert.ThrowsAsync<Azure.RequestFailedException>(() => Secrets.ReadAsync("user-a-claude"));
    }

    private sealed class NoCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext context, CancellationToken ct) => new("t", DateTimeOffset.MaxValue);
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken ct) => new(GetToken(context, ct));
    }

    private sealed class Vault : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _values = [];

        public HashSet<string> Deleted { get; } = [];
        public bool IsDown { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (IsDown) return Answer(HttpStatusCode.Forbidden, new { error = new { code = "Forbidden", message = "No" } });
            if (request.Headers.Authorization is null)
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", "Bearer authorization=\"https://login.example/tenant\", resource=\"https://vault.example\"");
                return challenge;
            }
            var parts = request.RequestUri!.AbsolutePath.Trim('/').Split('/');
            var (area, name) = (parts[0], parts[1]);
            object Found() => new { id = $"https://vault.example/secrets/{name}/1", value = _values.GetValueOrDefault(name), attributes = new { enabled = true }, recoveryId = $"https://vault.example/deletedsecrets/{name}" };
            HttpResponseMessage Missing() => Answer(HttpStatusCode.NotFound, new { error = new { code = "SecretNotFound", message = "Not here" } });
            switch (area, request.Method.Method)
            {
                case ("secrets", "PUT") when Deleted.Contains(name):
                    return Answer(HttpStatusCode.Conflict, new { error = new { code = "Conflict", message = "Deleted but recoverable" } });
                case ("secrets", "PUT"):
                    _values[name] = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.GetProperty("value").GetString()!;
                    return Answer(HttpStatusCode.OK, Found());
                case ("secrets", "GET"): return _values.ContainsKey(name) ? Answer(HttpStatusCode.OK, Found()) : Missing();
                case ("secrets", "DELETE"):
                    if (!_values.ContainsKey(name)) return Missing();
                    var gone = Answer(HttpStatusCode.OK, Found());
                    _values.Remove(name);
                    Deleted.Add(name);
                    return gone;
                case ("deletedsecrets", "GET"): return Deleted.Contains(name) ? Answer(HttpStatusCode.OK, Found()) : Missing();
                case ("deletedsecrets", "DELETE"): return Deleted.Remove(name) ? new HttpResponseMessage(HttpStatusCode.NoContent) : Missing();
                default: throw new NotSupportedException($"{request.Method} {request.RequestUri}");
            }
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, object body) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }
}

public class SecretStoreChoiceTests
{
    private static ISecretStore Open(params (string, string)[] settings) => SecretStores.Open(
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Item1, (string?)s.Item2))).Build());

    [Fact]
    public void In_Azure_secrets_are_in_the_vault() =>
        Assert.IsType<VaultSecretStore>(Open(("KeyVault", "https://example.vault.azure.net/"), ("Storage:Blob", "https://x.blob.core.windows.net/data")));

    [Fact]
    public async Task On_the_laptop_they_are_beside_the_data_and_not_in_it()
    {
        var data = Path.Combine(Path.GetTempPath(), "yourfeed-test-" + Guid.NewGuid().ToString("n"));
        try
        {
            await Open(("Storage:Folder", data + "/")).WriteAsync("user-a-claude", "first");
            Assert.False(Directory.Exists(data));
            Assert.Single(Directory.GetFiles(data + "-keys"));
        }
        finally { Directory.Delete(data + "-keys", recursive: true); }
    }

    [Fact]
    public void Without_either_nothing_starts() => Assert.Throws<InvalidOperationException>(() => Open());
}
