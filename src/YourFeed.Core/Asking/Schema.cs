using System.Text.Json;

namespace YourFeed.Core.Asking;

/// <summary>JSON schemas for answers. Every property is required and nothing else is allowed.</summary>
public static class Schema
{
    public static object Text => new { type = "string" };
    public static object Yes => new { type = "boolean" };
    public static object Number => new { type = "integer" };
    public static object OneOf(IEnumerable<string> values) => new { type = "string", @enum = values.ToArray() };
    public static object ListOf(object items) => new { type = "array", items };
    public static object Nullable(string type) => new { type = new[] { type, "null" } };

    public static object Object(params (string Name, object Schema)[] properties) => new
    {
        type = "object",
        properties = properties.ToDictionary(p => p.Name, p => p.Schema),
        required = properties.Select(p => p.Name).ToArray(),
        additionalProperties = false,
    };

    public static JsonElement Of(params (string Name, object Schema)[] properties) => JsonSerializer.SerializeToElement(Object(properties));
}
