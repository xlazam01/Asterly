namespace Planner.Engine;

/// <summary>
/// One night of the week ahead: the facts the week strip shows, worked out by the same engine and the same thresholds as
/// tonight's Conditions, so the strip and the Conditions verdict can never disagree. Conditions has no Verdict when there is no
/// forecast for the night (then only the astronomy is known). MoonLimitsBroadband is true when the Moon is up and lit enough to
/// block broadband for part of the dark: then broadband needs a target far enough from it (MoonRules), decided per target.
/// IsOutlook is true when the night is too far past the forecast's issue for it to be trusted (#138); OutlookReason then says why.
/// </summary>
public sealed record NightOutlook(
    DateOnly LocalDate,
    NightSummary Summary,
    ConditionsReport Conditions,
    double DarkHours,
    double MoonFreeDarkHours,
    bool MoonLimitsBroadband,
    bool IsOutlook = false,
    string? OutlookReason = null);

public static class WeekPlanner
{
    private const double SampleMinutes = 10.0;

    /// <summary>The outlook for each given Night, in order. The snapshot may cover only some of them.</summary>
    public static IReadOnlyList<NightOutlook> Outlook(Site site, IReadOnlyList<Night> nights, ConditionsSnapshot? snapshot, Thresholds? thresholds = null) =>
        nights.Select(night =>
        {
            var plan = NightPlanner.Plan(site, night, conditions: snapshot, thresholds: thresholds);
            var summary = plan.Night;
            var dark = summary is { DuskUtc: { } dusk, DawnUtc: { } dawn } ? (dawn - dusk).TotalHours : 0.0;
            var limits = thresholds ?? Thresholds.Default;
            var free = MoonFreeDarkHours(summary, limits);
            var astronomical = summary is { AstronomicalDuskUtc: { } from, AstronomicalDawnUtc: { } to } ? (to - from).TotalHours : 0.0;
            var reason = OutlookReason(summary, snapshot, limits);
            return new NightOutlook(
                night.LocalDate, summary, plan.Conditions, dark, free, astronomical > 0 && free < astronomical - 0.05, reason is not null, reason);
        }).ToList();

    /// <summary>
    /// Why the night is an outlook, or null when it is not: its dusk is more than <see cref="Thresholds.OutlookAfterDays"/> whole days
    /// after the forecast was issued (or after its first hour, when the source gives no issue time). Without a forecast or a dusk there
    /// is nothing to call an outlook.
    /// </summary>
    private static string? OutlookReason(NightSummary summary, ConditionsSnapshot? snapshot, Thresholds limits)
    {
        if (snapshot is null || snapshot.Hours.Count == 0 || summary.DuskUtc is not { } dusk)
            return null;

        var issued = snapshot.IssuedAtUtc ?? snapshot.Hours.Min(h => h.HourStartUtc);
        var days = (int)Math.Floor((dusk - issued).TotalDays);
        return days > limits.OutlookAfterDays ? $"Outlook: {days} days after the forecast was issued, more than {limits.OutlookAfterDays}" : null;
    }

    /// <summary>
    /// Hours of the astronomical night (broadband's part of the dark, #243) when the Moon is below the horizon or less than the
    /// blocking illumination (<see cref="MoonRules.MinIlluminationPercent"/>), from the Moon track sampled every ten minutes.
    /// </summary>
    private static double MoonFreeDarkHours(NightSummary summary, Thresholds limits)
    {
        if (summary is not { AstronomicalDuskUtc: { } dusk, AstronomicalDawnUtc: { } dawn, MoonTrack: { } track })
            return 0.0;

        var dim = summary.Moon.IlluminationPercent < limits.MoonMinIlluminationPercent;
        var free = 0.0;
        for (var i = 0; i + 1 < track.TimesUtc.Count; i++)
        {
            var from = track.TimesUtc[i] > dusk ? track.TimesUtc[i] : dusk;
            var to = track.TimesUtc[i + 1] < dawn ? track.TimesUtc[i + 1] : dawn;
            if (to <= from)
                continue;

            // Below the Horizon at its azimuth counts as down (#250); the track carries the Horizon under the Moon.
            var horizonDeg = track.HorizonDeg is { } h ? (h[i] + h[i + 1]) / 2 : 0.0;
            if (dim || (track.AltitudeDeg[i] + track.AltitudeDeg[i + 1]) / 2 <= horizonDeg)
                free += (to - from).TotalHours;
        }

        return free;
    }
}
