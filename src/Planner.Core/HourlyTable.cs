using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// One hour of the picked target's night (#136): where it is at the whole local hour, its airmass, the Moon's distance while the
/// Moon could block it, the forecast cloud of that hour, and the status the strip shows at that moment.
/// </summary>
public sealed record HourRow(
    DateTime Utc, string Time, double AltitudeDeg, double AzimuthDeg, double? Airmass, double? MoonDeg, double? CloudPercent,
    AvailabilityCause Cause, string StatusDetail, bool Transit)
{
    private static readonly CultureInfo Number = CultureInfo.InvariantCulture;

    public SignalLevel Level => Tonight.LevelOf(Cause);

    public string Status => Cause switch
    {
        AvailabilityCause.Usable => "usable",
        AvailabilityCause.Twilight => "twilight",
        AvailabilityCause.BelowHorizon => "below horizon",
        AvailabilityCause.BelowLimit => "below limit",
        AvailabilityCause.Moon => "Moon",
        AvailabilityCause.Cloud => "cloud",
        _ => "short window",
    };

    public string AltitudeText => $"{AltitudeDeg.ToString("0", Number)}°";
    public string AzimuthText => $"{AzimuthDeg.ToString("0", Number)}°";
    public string AirmassText => Airmass is { } x ? x.ToString("0.00", Number) : "–";
    public string MoonText => MoonDeg is { } d ? $"{Math.Floor(d).ToString("0", Number)}°" : "–";
    public string CloudText => CloudPercent is { } c ? $"{c.ToString("0", Number)} %" : "–";

    /// <summary>What a screen reader announces for the row: the same facts as the columns, in words.</summary>
    public string Spoken => $"{Time}{(Transit ? ", transit" : "")}, altitude {AltitudeText}, azimuth {AzimuthText}, airmass {AirmassText}, "
        + $"Moon {(MoonDeg is null ? "not a factor" : MoonText + " away")}, cloud {(CloudPercent is null ? "no forecast" : CloudText)}, {StatusDetail}";
}

/// <summary>The picked target hour by hour through the dark window, for Pro (#136). Every value is read off the engine's results.</summary>
public sealed record HourlyTable(IReadOnlyList<HourRow> Rows)
{
    /// <summary>
    /// One row per local hour that touches the dark window, from the hour it opens in to the hour it closes in. Positions come from
    /// the engine's sky profile (ten-minute samples, read at the hour between its two neighbours); the cause is the strip's, at that
    /// moment, with "cloud" where the sky allows it but the forecast rules the hour out (Tonight.NotClear, #251). Null without a
    /// profile or a dark window.
    /// </summary>
    public static HourlyTable? For(Pick pick, PickTimeline? timeline, NightSummary night, LocalTime local, ConditionsSnapshot? forecast, Thresholds limits)
    {
        if (timeline is null || pick.Sky is not { TimesUtc.Count: > 1 } sky || night is not { DuskUtc: { } dusk, DawnUtc: { } dawn })
            return null;

        var times = sky.TimesUtc;
        var span = (times[^1] - times[0]).TotalSeconds;
        var hours = forecast?.Hours.GroupBy(h => h.HourStartUtc).ToDictionary(g => g.Key, g => g.Last());
        var clouded = Tonight.NotClear(forecast, limits, night);

        // The highest point: the meridian crossing when the engine has one, else the chart's peak inside the axis.
        var transit = pick.MeridianCrossingUtc
            ?? (timeline.Chart.Transit is { } peak ? times[0].AddSeconds(peak.At * span) : null);

        var rows = new List<HourRow>();
        foreach (var (utc, _) in local.WholeHours(dusk.AddMinutes(-59), dawn))
        {
            if (utc < times[0] || utc > times[^1])
                continue;

            var after = Math.Max(1, Enumerable.Range(0, times.Count).First(i => times[i] >= utc));
            var before = after - 1;
            var f = (utc - times[before]).TotalSeconds / (times[after] - times[before]).TotalSeconds;
            double Between(IReadOnlyList<double> v) => v[before] + f * (v[after] - v[before]);

            var altitude = Between(sky.TargetAltitudeDeg);
            var turn = ((sky.TargetAzimuthDeg[after] - sky.TargetAzimuthDeg[before]) % 360 + 540) % 360 - 180;
            var azimuth = ((sky.TargetAzimuthDeg[before] + f * turn) % 360 + 360) % 360;
            double? moon = sky.MoonSeparationDeg is { } separation && !double.IsNaN(separation[before]) && !double.IsNaN(separation[after])
                ? Between(separation)
                : null;
            var hour = hours is not null && hours.TryGetValue(utc, out var h) ? h : null;

            var cause = Tonight.CauseAt(timeline, (utc - times[0]).TotalSeconds / span, altitude);
            if (cause is AvailabilityCause.Usable or AvailabilityCause.ShortWindow && clouded(utc))
                cause = AvailabilityCause.Cloud;

            var detail = new AvailabilityCell(0, 0, Tonight.LevelOf(cause), cause).CauseText(timeline.Chart.LimitLabel)!;
            rows.Add(new HourRow(
                utc, local.HourLabel(utc, "HH:mm"), altitude, azimuth, Airmass.Of(altitude), moon, hour?.CloudCoverPercent, cause, detail,
                transit is { } t && utc <= t && t < utc.AddHours(1)));
        }

        return rows.Count == 0 ? null : new HourlyTable(rows);
    }
}
