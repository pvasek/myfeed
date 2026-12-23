using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using YourFeed.Claude;
using YourFeed.Core.Asking;

namespace YourFeed.Tests.Editing;

/// <summary>The real SDK against a local stand-in for the API.</summary>
public sealed class ClaudeApiTests : IAsyncLifetime
{
    private readonly WebApplication _server;
    private JsonElement _request;
    private Func<IResult> _answer = () => Message("hello");

    public ClaudeApiTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _server = builder.Build();
        _server.MapPost("/v1/messages", (JsonElement body) => { _request = body; return _answer(); });
    }

    public Task InitializeAsync() => ((IHost)_server).StartAsync();
    public async Task DisposeAsync() => await _server.DisposeAsync();

    private static IResult Message(string text, string stop = "end_turn") => Results.Json(new
    {
        id = "msg_1", type = "message", role = "assistant", model = "claude-haiku-5-5", content = new[] { new { type = "text", text } },
        stop_reason = stop, stop_sequence = (string?)null, usage = new { input_tokens = 120, output_tokens = 30 },
    });

    private Task<ClaudeReply> Send(bool thinking = false, JsonElement? schema = null, string model = "claude-haiku-5-5") =>
        new ClaudeApi("test-key", _server.Urls.Single()).SendAsync(new ClaudeCall("screen", model, "Instructions", "{\"a\":1}", schema, 500, thinking));

    [Fact]
    public async Task Instructions_and_data_are_sent_separately()
    {
        await Send();
        Assert.Equal("Instructions", _request.GetProperty("system").GetString());
        var message = _request.GetProperty("messages")[0];
        Assert.Equal("user", message.GetProperty("role").GetString());
        Assert.Contains("{\\u0022a\\u0022:1}", message.GetProperty("content").GetRawText().Replace("\\\"", "\\u0022"));
        Assert.Equal((500, "claude-haiku-5-5"), (_request.GetProperty("max_tokens").GetInt32(), _request.GetProperty("model").GetString()));
    }

    [Fact]
    public async Task A_schema_is_sent_as_structured_output()
    {
        await Send(schema: Schema.Of(("keep", Schema.Yes)));
        var format = _request.GetProperty("output_config").GetProperty("format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.Equal("object", format.GetProperty("schema").GetProperty("type").GetString());
        Assert.False(format.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public async Task Without_thinking_it_is_disabled()
    {
        await Send(thinking: false);
        Assert.Equal("disabled", _request.GetProperty("thinking").GetProperty("type").GetString());
    }

    [Fact]
    public async Task With_thinking_nothing_is_said_about_it_and_effort_is_medium()
    {
        await Send(thinking: true, model: "claude-opus-5-5");
        Assert.False(_request.TryGetProperty("thinking", out _));
        Assert.Equal("medium", _request.GetProperty("output_config").GetProperty("effort").GetString());
    }

    [Fact]
    public async Task The_answer_carries_text_and_usage() =>
        Assert.Equal(new ClaudeReply("hello", ClaudeStop.End, new ClaudeUsage(120, 30)), await Send());

    [Theory]
    [InlineData("max_tokens", ClaudeStop.CutOff)]
    [InlineData("refusal", ClaudeStop.Refused)]
    [InlineData("schema_enforcement_failed", ClaudeStop.WrongShape)]
    [InlineData("end_turn", ClaudeStop.End)]
    public async Task The_way_it_stopped_is_reported(string reason, ClaudeStop stop)
    {
        _answer = () => Message("x", reason);
        Assert.Equal(stop, (await Send()).Stop);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    public async Task An_error_is_explained_without_the_key(int status)
    {
        _answer = () => Results.Json(new { type = "error", error = new { type = "invalid_request_error", message = "bad" } }, statusCode: status);
        var e = await Assert.ThrowsAsync<ClaudeFailedException>(() => Send());
        Assert.DoesNotContain("test-key", e.ToString());
    }

    private static string Event(string type, object data) => $"event: {type}\ndata: {JsonSerializer.Serialize(data)}\n\n";

    private static string Stream(string? stop) =>
        Event("message_start", new { type = "message_start", message = new { id = "m", type = "message", role = "assistant", model = "claude-opus-5-5", content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null, usage = new { input_tokens = 70, output_tokens = 1 } } })
        + Event("content_block_start", new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } })
        + Event("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = "Hello " } })
        + Event("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = "there" } })
        + Event("content_block_stop", new { type = "content_block_stop", index = 0 })
        + (stop is null ? "" : Event("message_delta", new { type = "message_delta", delta = new { stop_reason = stop, stop_sequence = (string?)null }, usage = new { output_tokens = 9 } })
            + Event("message_stop", new { type = "message_stop" }));

    [Theory]
    [InlineData("end_turn", ClaudeStop.End)]
    [InlineData("refusal", ClaudeStop.Refused)]
    [InlineData("max_tokens", ClaudeStop.CutOff)]
    [InlineData(null, ClaudeStop.CutOff)]
    public async Task An_answer_is_streamed_with_how_it_stopped_and_what_it_used(string? reason, ClaudeStop stop)
    {
        _answer = () => Results.Text(Stream(reason), "text/event-stream");
        var parts = new List<ClaudePart>();
        await foreach (var part in new ClaudeApi("test-key", _server.Urls.Single()).StreamAsync(new ClaudeCall("ask", "claude-opus-5-5", "I", "{}", null, 500, true))) parts.Add(part);

        Assert.Equal("Hello there", string.Concat(parts.Select(p => p.Text)));
        Assert.Equal(stop, parts[^1].Stop);
        Assert.Equal(new ClaudeUsage(70, reason is null ? 0 : 9), parts[^1].Usage);
        Assert.True(_request.GetProperty("stream").GetBoolean());
    }
}
