using System.Collections.Concurrent;
using System.Text.Json;
using YourFeed.Core.Asking;

namespace YourFeed.Tests.Editing;

/// <summary>Answers as a test says. The last answer given for a step is repeated.</summary>
public sealed class FakeClaude : IClaudeApi
{
    private readonly ConcurrentDictionary<string, Queue<Func<ClaudeCall, ClaudeReply>>> _answers = new();

    public ConcurrentQueue<ClaudeCall> Calls { get; } = new();

    public ClaudeUsage Usage { get; set; } = new(1000, 100);

    public FakeClaude On(string step, params Func<ClaudeCall, ClaudeReply>[] answers)
    {
        _answers[step] = new(answers);
        return this;
    }

    public FakeClaude On(string step, Func<JsonElement, object> answer) =>
        On(step, call => Reply(answer(JsonDocument.Parse(call.Data).RootElement)));

    public ClaudeReply Reply(object answer) => new(JsonSerializer.Serialize(answer, JsonSerializerOptions.Web), ClaudeStop.End, Usage);

    public ClaudeReply Raw(string text, ClaudeStop stop = ClaudeStop.End) => new(text, stop, Usage);

    public Task<ClaudeReply> SendAsync(ClaudeCall call, CancellationToken ct = default)
    {
        Calls.Enqueue(call);
        Func<ClaudeCall, ClaudeReply> answer;
        lock (_answers)
        {
            if (!_answers.TryGetValue(call.Step, out var queue)) throw new ClaudeFailedException($"Nothing scripted for {call.Step}.");
            answer = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        }
        return Task.FromResult(answer(call));
    }

    /// <summary>The same answer, word by word.</summary>
    public async IAsyncEnumerable<ClaudePart> StreamAsync(ClaudeCall call, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var reply = await SendAsync(call, ct);
        yield return ClaudePart.Used(reply.Usage with { Output = 0 });
        foreach (var word in System.Text.RegularExpressions.Regex.Split(reply.Text, "(?<= )")) yield return ClaudePart.Of(word);
        yield return ClaudePart.Ended(reply.Stop, reply.Usage);
    }

    public IReadOnlyList<ClaudeCall> CallsTo(string step) => [.. Calls.Where(c => c.Step == step)];
}
