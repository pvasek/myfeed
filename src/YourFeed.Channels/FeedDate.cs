using System.Globalization;
using System.Text.RegularExpressions;

namespace YourFeed.Channels;

/// <summary>Dates as feeds really write them.</summary>
public static partial class FeedDate
{
    private static readonly Dictionary<string, string> Zones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UT"] = "+00:00", ["UTC"] = "+00:00", ["GMT"] = "+00:00", ["Z"] = "+00:00", ["EST"] = "-05:00", ["EDT"] = "-04:00", ["CST"] = "-06:00",
        ["CDT"] = "-05:00", ["MST"] = "-07:00", ["MDT"] = "-06:00", ["PST"] = "-08:00", ["PDT"] = "-07:00", ["CET"] = "+01:00", ["CEST"] = "+02:00", ["BST"] = "+01:00",
    };

    private static readonly string[] Formats =
        [.. from month in new[] { "MMM", "MMMM" } from year in new[] { "yyyy", "yy" } from time in new[] { "H:m:s", "H:m" } from zone in new[] { " zzz", "" }
            select $"d {month} {year} {time}{zone}"];

    public static DateTimeOffset? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // A wrong weekday would otherwise make a good date unreadable.
        var date = Weekday().Replace(text.Trim(), "");
        date = ZoneName().Replace(date, m => Zones.TryGetValue(m.Groups[1].Value, out var offset) ? " " + offset : m.Value);
        date = Fraction().Replace(date, "$1"); // .NET reads at most seven digits

        const DateTimeStyles style = DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces;
        var read = DateTimeOffset.TryParseExact(date, Formats, CultureInfo.InvariantCulture, style, out var parsed)
            || DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, style, out parsed);
        return read && parsed.Year >= 1990 ? parsed.ToUniversalTime() : null;
    }

    [GeneratedRegex(@"^[A-Za-z]{3,9},?\s+(?=\d)")]
    private static partial Regex Weekday();

    [GeneratedRegex(@"\s([A-Za-z]{1,4})$")]
    private static partial Regex ZoneName();

    [GeneratedRegex(@"(\.\d{7})\d+")]
    private static partial Regex Fraction();
}
