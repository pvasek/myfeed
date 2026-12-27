using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration.UserSecrets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using YourFeed.Claude;
using YourFeed.Collector;
using YourFeed.Core.Asking;
using YourFeed.Web;

namespace YourFeed.Tests.Editing;

/// <summary>Keys and the real SDK, against a local stand-in for the API.</summary>
public sealed class ClaudeKeyTests : IAsyncLifetime
{
    private readonly WebApplication _server;
    private HttpStatusCode _status = HttpStatusCode.OK;
    private string _headers = "";

    public ClaudeKeyTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _server = builder.Build();
        _server.MapGet("/v1/models", (HttpContext context) =>
        {
            _headers = string.Join(' ', context.Request.Headers.Select(h => h.Value));
            return _status == HttpStatusCode.OK ? Results.Json(new { data = Array.Empty<object>(), has_more = false, first_id = (string?)null, last_id = (string?)null })
                : Results.Json(new { type = "error", error = new { type = "authentication_error", message = "invalid x-api-key" } }, statusCode: (int)_status);
        });
    }

    public Task InitializeAsync() => ((IHost)_server).StartAsync();
    public async Task DisposeAsync() => await _server.DisposeAsync();

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.BadRequest, true)]
    public async Task A_key_counts_as_bad_only_when_it_is_refused(HttpStatusCode status, bool isAccepted)
    {
        _status = status;
        Assert.Equal(isAccepted, await new ClaudeKeys(_server.Urls.Single()).AcceptsAsync("the-key"));
        Assert.Contains("the-key", _headers);
    }

    [Fact]
    public async Task Without_a_key_Claude_is_not_called_and_the_message_says_where_to_add_one()
    {
        var call = new ClaudeCall("screen", "claude-haiku-5-5", "", "{}", null, 10, false);
        Assert.Contains("Settings", (await Assert.ThrowsAsync<ClaudeFailedException>(() => new ClaudeKeys().Open(null).SendAsync(call))).Message);
    }

    [Theory]
    [InlineData(typeof(WebProgram))]
    [InlineData(typeof(CollectorProgram))]
    public void Both_programs_share_one_place_for_settings(Type program) =>
        Assert.Equal("yourfeed", program.Assembly.GetCustomAttribute<UserSecretsIdAttribute>()?.UserSecretsId);
}
