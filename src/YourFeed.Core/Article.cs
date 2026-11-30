using System.Text.Json.Serialization;

namespace YourFeed.Core;

[JsonConverter(typeof(JsonStringEnumConverter<TextKind>))]
public enum TextKind { Full, Excerpt }

/// <summary>What is known of an item's text, and its stored picture.</summary>
public sealed record Article(TextKind Kind, string Text, string? Image)
{
    public const int MaxText = 50_000;
}

/// <summary>The whole text of an item as its feed carried it.</summary>
public sealed record FeedText(string Text);
