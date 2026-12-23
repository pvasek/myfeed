using System.Runtime.CompilerServices;
using System.Text.Json;
using YourFeed.Storage;

namespace YourFeed.Core.Asking;

/// <summary>The only way to ask Claude anything.</summary>
public sealed class ClaudeSteps(IClaudeApi api, IDocumentStore store, TimeProvider clock)
{
    private readonly Spending _spending = new(store, clock);

    public static readonly IReadOnlyDictionary<string, (string Model, bool Thinking, int MaxTokens)> Defaults = new Dictionary<string, (string, bool, int)>
    {
        [Step.Screen] = ("claude-haiku-5-5", false, 1000),
        [Step.Edition] = ("claude-sonnet-5-6", true, 32000),
        [Step.Summary] = ("claude-haiku-5-5", false, 2000),
        [Step.Explain] = ("claude-sonnet-5-6", true, 16000),
        [Step.Site] = ("claude-haiku-5-5", false, 2000),
        [Step.Resolve] = ("claude-opus-5-5", true, 8000),
        [Step.Learn] = ("claude-haiku-5-5", false, 4000),
        [Step.Ask] = ("claude-opus-5-5", true, 8000),
    };

    /// <summary>Asks for an answer of a given shape.</summary>
    /// <exception cref="ClaudeFailedException">When there is no answer of that shape.</exception>
    public async Task<T> AskAsync<T>(string step, string instructions, object data, JsonElement schema, CancellationToken ct = default) where T : class
    {
        var (model, thinking, maxTokens) = await ModelOfAsync(step, ct);
        var call = new ClaudeCall(step, model, instructions, JsonSerializer.Serialize(data, JsonSerializerOptions.Web), schema, maxTokens, thinking);
        var reply = await SendAsync(call, ct);
        try
        {
            return JsonSerializer.Deserialize<T>(reply.Text, Strict) ?? throw new ClaudeFailedException("Claude's answer was empty.");
        }
        catch (JsonException e)
        {
            throw new ClaudeFailedException("Claude's answer could not be read.", e);
        }
    }

    /// <summary>Asks for text, part by part.</summary>
    public async IAsyncEnumerable<string> StreamAsync(string step, string instructions, object data, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if ((await _spending.MonthAsync(ct)).LimitReached) throw new ClaudeLimitException();

        var (model, thinking, maxTokens) = await ModelOfAsync(step, ct);
        var call = new ClaudeCall(step, model, instructions, JsonSerializer.Serialize(data, JsonSerializerOptions.Web), null, maxTokens, thinking);
        var (usage, written) = (new ClaudeUsage(call.Data.Length / 3, 0), 0);
        ClaudeStop? stop = null;
        var parts = api.StreamAsync(call, ct).GetAsyncEnumerator(ct);
        try
        {
            while (true)
            {
                try
                {
                    if (!await parts.MoveNextAsync()) break;
                }
                catch (Exception e) when (e is not ClaudeFailedException && !ct.IsCancellationRequested)
                {
                    throw new ClaudeFailedException("Claude could not be reached.", e);
                }
                var part = parts.Current;
                if (part.Usage is not null) usage = part.Usage;
                if (part.Stop is not null) stop = part.Stop;
                if (part.Text is null) continue;
                written += part.Text.Length;
                yield return part.Text;
            }
        }
        finally
        {
            await parts.DisposeAsync();
            // A reader who walks away still costs what was written until then, estimated from its length.
            var known = stop is not null ? usage : usage with { Output = Math.Max(usage.Output, written / 3) };
            await _spending.RecordAsync(step, model, known, CancellationToken.None);
        }
        if (stop == ClaudeStop.Refused) throw new ClaudeFailedException("Claude declined to answer.");
        if (stop != ClaudeStop.End) throw new ClaudeFailedException("Claude's answer was cut off.");
    }

    private async Task<(string Model, bool Thinking, int MaxTokens)> ModelOfAsync(string step, CancellationToken ct)
    {
        var usual = Defaults[step];
        var settings = (await store.ReadAsync<Settings>(Documents.Settings, ct))?.Value ?? new Settings();
        var model = settings.Models.GetValueOrDefault(step) ?? usual.Model;
        // Only Haiku can do without thinking. With thinking, an answer needs more room.
        var thinking = usual.Thinking || !model.StartsWith("claude-haiku", StringComparison.Ordinal);
        return (model, thinking, thinking && !usual.Thinking ? usual.MaxTokens + 8000 : usual.MaxTokens);
    }

    private async Task<ClaudeReply> SendAsync(ClaudeCall call, CancellationToken ct)
    {
        if ((await _spending.MonthAsync(ct)).LimitReached) throw new ClaudeLimitException();

        ClaudeReply reply;
        try { reply = await api.SendAsync(call, ct); }
        catch (Exception e) when (e is not ClaudeFailedException && !ct.IsCancellationRequested)
        {
            throw new ClaudeFailedException("Claude could not be reached.", e);
        }
        await _spending.RecordAsync(call.Step, call.Model, reply.Usage, ct);
        return reply.Stop switch
        {
            ClaudeStop.Refused => throw new ClaudeFailedException("Claude declined to answer."),
            ClaudeStop.CutOff => throw new ClaudeFailedException("Claude's answer was cut off."),
            ClaudeStop.WrongShape => throw new ClaudeFailedException("Claude's answer did not have the right shape."),
            _ => reply,
        };
    }

    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true };
}
