using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Anthropic.Models.Models;
using YourFeed.Core.Asking;

namespace YourFeed.Claude;

/// <summary>The official SDK with somebody's key.</summary>
public sealed class ClaudeKeys(string? baseUrl = null) : IClaudeKeys
{
    public IClaudeApi Open(string? key) => key is null ? new NoClaude() : new ClaudeApi(key, baseUrl);

    public async Task<bool> AcceptsAsync(string key, CancellationToken ct = default)
    {
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(ct);
        soon.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await ClaudeApi.ClientFor(key, baseUrl).Models.List(new ModelListParams { Limit = 1 }, soon.Token);
            return true;
        }
        catch (Exception e) when (e is AnthropicUnauthorizedException or AnthropicForbiddenException) { return false; }
        catch (Exception) when (!ct.IsCancellationRequested) { return true; }
    }
}

/// <summary>The Claude API through the official SDK.</summary>
public sealed class ClaudeApi(string apiKey, string? baseUrl = null) : IClaudeApi
{
    private readonly AnthropicClient _client = ClientFor(apiKey, baseUrl);

    internal static AnthropicClient ClientFor(string apiKey, string? baseUrl) => baseUrl is null
        ? new AnthropicClient { ApiKey = apiKey }
        : new AnthropicClient { ApiKey = apiKey, BaseUrl = baseUrl };

    public async Task<ClaudeReply> SendAsync(ClaudeCall call, CancellationToken ct = default)
    {
        try
        {
            var message = await _client.Messages.Create(Parameters(call), ct);
            var text = string.Concat(message.Content.Select(b => b.Value).OfType<TextBlock>().Select(b => b.Text));
            return new ClaudeReply(text, StopOf(message.StopReason?.Raw()), new ClaudeUsage(message.Usage.InputTokens, message.Usage.OutputTokens));
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw new ClaudeFailedException("Claude could not be reached.", e);
        }
    }

    public async IAsyncEnumerable<ClaudePart> StreamAsync(ClaudeCall call, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var (input, output) = (0L, 0L);
        string? reason = null;
        await foreach (var e in _client.Messages.CreateStreaming(Parameters(call), ct))
        {
            if (e.TryPickStart(out var start))
            {
                input = start.Message.Usage.InputTokens;
                yield return ClaudePart.Used(new ClaudeUsage(input, 0));
            }
            else if (e.TryPickContentBlockDelta(out var block) && block.Delta.TryPickText(out var text))
            {
                yield return ClaudePart.Of(text.Text);
            }
            else if (e.TryPickDelta(out var delta))
            {
                output = delta.Usage.OutputTokens;
                reason = delta.Delta.StopReason?.Raw() ?? reason;
            }
        }
        // A stream that breaks off has no reason for stopping.
        yield return ClaudePart.Ended(reason is null ? ClaudeStop.CutOff : StopOf(reason), new ClaudeUsage(input, output));
    }

    private static MessageCreateParams Parameters(ClaudeCall call)
    {
        var format = call.Schema is { } schema
            ? new JsonOutputFormat { Schema = schema.EnumerateObject().ToDictionary(p => p.Name, p => p.Value) }
            : null;
        var parameters = new MessageCreateParams
        {
            Model = call.Model,
            MaxTokens = call.MaxTokens,
            System = call.Instructions,
            Messages = [new UserMessageParam { Content = call.Data }],
            OutputConfig = new OutputConfig { Format = format, Effort = call.Thinking ? Effort.Medium : Effort.Low },
        };
        // Opus always thinks and refuses to be told otherwise, so nothing is sent for it.
        return call.Thinking ? parameters : parameters with { Thinking = new ThinkingConfigDisabled() };
    }

    private static ClaudeStop StopOf(string? reason) => reason switch
    {
        "refusal" => ClaudeStop.Refused,
        "max_tokens" or "model_context_window_exceeded" => ClaudeStop.CutOff,
        "schema_enforcement_failed" => ClaudeStop.WrongShape,
        _ => ClaudeStop.End,
    };
}
