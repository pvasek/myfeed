namespace YourFeed.Core;

/// <summary>Days as the owner sees them.</summary>
public sealed class LocalTime(TimeZoneInfo zone)
{
    public LocalTime(string? zoneId) : this(TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrEmpty(zoneId) ? "UTC" : zoneId)) { }

    public DateOnly DayOf(DateTimeOffset time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, zone).DateTime);

    /// <summary>The moment a local clock time happens on a day. A time skipped by a clock change is the moment after it.</summary>
    public DateTimeOffset At(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(30);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}
