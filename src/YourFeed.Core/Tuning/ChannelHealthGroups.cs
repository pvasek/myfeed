namespace YourFeed.Core.Tuning;

public enum HealthGroup { Recent, ThisYear, Quiet, Silent, Unreadable, Broken, Unknown }

public static class ChannelHealthGroups
{
    private const int FailuresBeforeBroken = 5;

    public static HealthGroup Of(ChannelHealth health, DateTimeOffset now)
    {
        // A site that answers, but not with something that can be read, may be fine for others.
        if (health.Failures >= FailuresBeforeBroken)
            return health.LastError is { } e && (e.Contains("not a feed") || e.Contains("refused")) ? HealthGroup.Unreadable : HealthGroup.Broken;
        if (health.NewestEntry is not { } newest) return HealthGroup.Unknown;
        return (now - newest).TotalDays switch
        {
            < 30 => HealthGroup.Recent,
            < 365 => HealthGroup.ThisYear,
            < 3 * 365 => HealthGroup.Quiet,
            _ => HealthGroup.Silent,
        };
    }

    /// <summary>It can be read, but has been silent for far longer than usual.</summary>
    public static bool IsUnusuallySilent(ChannelHealth health, DateTimeOffset now) =>
        health is { UsualDays: { } usual, NewestEntry: { } newest } && (now - newest).TotalDays > Math.Max(30, 6 * usual);
}
