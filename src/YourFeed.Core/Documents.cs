using System.Globalization;

namespace YourFeed.Core;

/// <summary>Where everything is stored.</summary>
public static class Documents
{
    public const string LastRun = "runs/latest.json";
    public const string RunLease = "runs/lease.json";
    public const string Channels = "sources/channels.json";

    public const string People = "sources/people.json";
    public const string Rejections = "sources/rejections.json";
    public const string Suggestions = "sources/suggestions.json";
    public const string HandleQueue = "sources/queue.json";
    public const string Counts = "sources/counts.json";
    public const string LastArchive = "sources/archive.json";
    public const string Moves = "index/moves.json";
    public const string Rechecks = "index/rechecks.json";
    public const string Nitter = "index/nitter.json";
    public const string XAccounts = "index/x-accounts.json";
    public static string XUsage(string month) => $"x/usage-{month}.jsonl";
    public const string Mentions = "index/mentions.json";
    public const string DigestsFolder = "digests/";
    public static string Digest(DateTimeOffset at, string itemId) => $"{DigestsFolder}{at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}-{itemId}.json";
    public static DateOnly? DigestDay(string name) =>
        DateOnly.TryParseExact(name.AsSpan(DigestsFolder.Length, Math.Min(10, name.Length - DigestsFolder.Length)), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    public const string Health = "sources/health.json";

    public static string Seen(string channelId) => $"index/seen/{channelId}.json";

    public const string ItemsFolder = "items/";
    public const string VerdictsFolder = "verdicts/";
    public const string ReaderState = "user/state.json";
    public static string Events(DateTimeOffset at) => $"user/events-{at.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture)}.jsonl";
    public const string Preferences = "user/preferences.json";
    public const string Learned = "user/learned.json";
    public const string Settings = "user/settings.json";
    public const string Approved = "access/approved.json";
    public const string ArticlesFolder = "articles/";
    public static string FeedText(string itemId) => $"texts/{itemId}.json";
    public static string Article(string itemId) => ArticlesFolder + itemId + ".json";
    public static string Image(string hash) => $"images/{hash}.jpg";
    public static string Usage(string month) => $"claude/usage-{month}.jsonl";
    public const string Topics = "user/topics.json";

    public static string Items(DateOnly day) => ItemsFolder + DayFile(day);
    public static DateOnly? ItemsDay(string name) => DayOf(name, ItemsFolder);
    public static string Verdicts(DateOnly day) => VerdictsFolder + DayFile(day);
    public static DateOnly? VerdictsDay(string name) => DayOf(name, VerdictsFolder);

    public const string EditionsFolder = "editions/";
    public const string Placed = "index/placed.json";
    public const string Links = "index/links.json";
    public const string Draft = "index/draft.json";
    public static string Story(string id) => $"stories/{id}.json";
    public static string Explainer(string storyId) => $"explainers/{storyId}.json";
    public static string Edition(DateTimeOffset slot) => EditionsFolder + slot.UtcDateTime.ToString(SlotFormat, CultureInfo.InvariantCulture) + ".json";
    public static DateTimeOffset? EditionSlot(string name) =>
        DateTime.TryParseExact(name[EditionsFolder.Length..], SlotFormat + "'.json'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var slot) ? new DateTimeOffset(slot) : null;

    private const string SlotFormat = "yyyy-MM-dd'T'HHmm";

    private static string DayFile(DateOnly day) => day.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) + ".jsonl";

    private static DateOnly? DayOf(string name, string folder) =>
        DateOnly.TryParseExact(name[folder.Length..], "yyyy/MM/dd'.jsonl'", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
