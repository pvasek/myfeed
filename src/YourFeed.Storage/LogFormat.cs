using System.Text;
using System.Text.Json;

namespace YourFeed.Storage;

/// <summary>JSON lines, shared by every store.</summary>
internal static class LogFormat
{
    // Starts with a line break, so a line cut off by a crash never swallows the record after it.
    public static byte[] Write<T>(IEnumerable<T> records) =>
        Encoding.UTF8.GetBytes("\n" + string.Concat(records.Select(r => JsonSerializer.Serialize(r, JsonSerializerOptions.Web) + "\n")));

    public static IReadOnlyList<T> Read<T>(byte[] content) where T : ILogRecord
    {
        var byId = new OrderedDictionary<string, T>();
        foreach (var line in Encoding.UTF8.GetString(content).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var record = JsonSerializer.Deserialize<T>(line, JsonSerializerOptions.Web)!;
                byId[record.Id] = record;
            }
            catch (JsonException)
            {
                // A line cut off by a crash.
            }
        }
        return [.. byId.Values];
    }
}
