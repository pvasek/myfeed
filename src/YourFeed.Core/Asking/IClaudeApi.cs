using System.Text.Json;

namespace YourFeed.Core.Asking;

/// <summary>The Claude API, as far as the app needs it.</summary>
public interface IClaudeApi
{
    /// <exception cref="ClaudeFailedException">When there is no answer.</exception>
    Task<ClaudeReply> SendAsync(ClaudeCall call, CancellationToken ct = default);

    /// <summary>The answer as it is written, and at the end how it stopped and what it used.</summary>
    IAsyncEnumerable<ClaudePart> StreamAsync(ClaudeCall call, CancellationToken ct = default);
}

public sealed record ClaudePart(string? Text, ClaudeStop? Stop, ClaudeUsage? Usage)
{
    public static ClaudePart Of(string text) => new(text, null, null);
    public static ClaudePart Used(ClaudeUsage usage) => new(null, null, usage);
    public static ClaudePart Ended(ClaudeStop stop, ClaudeUsage usage) => new(null, stop, usage);
}

/// <param name="Instructions">Written by the app. Never contains text from sources.</param>
/// <param name="Data">JSON with text from sources, which is not trusted.</param>
/// <param name="Schema">The shape of the answer, or nothing for plain text.</param>
public sealed record ClaudeCall(string Step, string Model, string Instructions, string Data, JsonElement? Schema, int MaxTokens, bool Thinking);

/// <summary>The answer is only to be used when it came to its end.</summary>
public enum ClaudeStop { End, CutOff, Refused, WrongShape }

public sealed record ClaudeReply(string Text, ClaudeStop Stop, ClaudeUsage Usage);

public sealed record ClaudeUsage(long Input, long Output);

/// <summary>No usable answer. The message is written for the owner to read.</summary>
public class ClaudeFailedException(string reason, Exception? inner = null) : Exception(reason, inner);

/// <summary>The month's limit has been reached, and nothing was asked.</summary>
public sealed class ClaudeLimitException() : ClaudeFailedException("This month's spending limit for Claude has been reached.");

/// <summary>What Claude is asked to do.</summary>
public static class Step
{
    public const string Screen = "screen";
    public const string Edition = "edition";
    public const string Summary = "summary";
    public const string Explain = "explain";
    public const string Ask = "ask";
    public const string Site = "site";
    public const string Learn = "learn";
    public const string Resolve = "resolve";
}
