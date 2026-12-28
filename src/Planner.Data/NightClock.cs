using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// Resolves local dates to Nights at the edge, so the engine itself stays in UTC (ADR 0001).
/// A Night is identified by the local date on which it starts; searching begins at local noon.
/// </summary>
public static class NightClock
{
    private static readonly TimeSpan Noon = TimeSpan.FromHours(12);

    public static Night ForLocalDate(Site site, DateOnly localDate)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(site.TimeZone);
        var localNoon = DateTime.SpecifyKind(localDate.ToDateTime(TimeOnly.FromTimeSpan(Noon)), DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(localNoon, zone);
        return new Night(localDate, DateTime.SpecifyKind(utc, DateTimeKind.Utc));
    }

    /// <summary>
    /// Before local noon, "tonight" is still the Night that began the evening before, until that Night's dawn (nautical, #243); after it,
    /// the morning already looks ahead to the coming Night. A Night without any dark keeps the noon rule.
    /// </summary>
    public static Night Tonight(Site site, DateTimeOffset now)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(site.TimeZone);
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var date = DateOnly.FromDateTime(local.DateTime);
        if (local.TimeOfDay >= Noon)
            return ForLocalDate(site, date);

        var previous = ForLocalDate(site, date.AddDays(-1));
        return NightPlanner.DawnUtc(site, previous) is { } dawn && now.UtcDateTime >= dawn ? ForLocalDate(site, date) : previous;
    }
}
