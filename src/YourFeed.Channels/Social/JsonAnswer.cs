using System.Text.Json;

namespace YourFeed.Channels.Social;

internal static class JsonAnswer
{
    /// <summary>Nothing when the answer isn't what it should be.</summary>
    public static T? Read<T>(byte[] body) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(body); }
        catch (JsonException) { return null; }
    }
}
