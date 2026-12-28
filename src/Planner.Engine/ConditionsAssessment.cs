using System.Globalization;

namespace Planner.Engine;

internal static class ConditionsAssessment
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private readonly record struct Slot(HourlyConditions Hour, DateTime Start, DateTime End, bool Clear);

    /// <summary>The reason a narrowband-only night (#243) carries, so its verdict never reads as an ordinary night's.</summary>
    internal const string NarrowbandOnlyReason = "No usable astronomical night: narrowband only, in the nautical dark (Sun below -12°).";

    public static ConditionsReport Assess(
        ConditionsSnapshot? snapshot, DateTime? duskUtc, DateTime? dawnUtc, Thresholds? thresholds = null, bool narrowbandOnly = false)
    {
        var t = thresholds ?? Thresholds.Default;
        if (snapshot is null)
            return ConditionsReport.NotAvailable;

        if (duskUtc is not { } dusk || dawnUtc is not { } dawn)
        {
            var reasons = new[] { "No dark: the Sun stays above -12°." };
            return new ConditionsReport(true, new Verdict(VerdictLevel.NoGo, 0, null, null, 0, reasons), Array.Empty<WeatherWarning>());
        }

        // The hours of the snapshot clipped to the Night, in order.
        // An hour listed more than once counts once; the last entry wins.
        var slots = snapshot.Hours
            .GroupBy(h => h.HourStartUtc)
            .Select(g => g.Last())
            .OrderBy(h => h.HourStartUtc)
            .Select(h => new Slot(h, Max(h.HourStartUtc, dusk), Min(h.HourStartUtc + Hour, dawn), IsClear(h, t)))
            .Where(s => s.End > s.Start)
            .ToList();

        if (snapshot.IsOld && slots.Count > 0)
            return new ConditionsReport(true, null, WarningsFor(slots, t), ForecastOld: true);

        var verdict = VerdictFor(slots, dawn - dusk, t);
        if (narrowbandOnly)
            verdict = verdict with { Reasons = verdict.Reasons.Prepend(NarrowbandOnlyReason).ToList() };

        return new ConditionsReport(true, verdict, WarningsFor(slots, t));
    }

    private static bool IsClear(HourlyConditions hour, Thresholds t) => ConditionsRules.IsClear(hour, t);

    /// <summary>
    /// The stretches to take out of the usable windows (#77): the forecast hours that are not clear and, when the forecast reaches the
    /// night, the parts of the night it does not cover, which are unknown rather than clear (#178). A night the forecast does not reach
    /// at all counts by the astronomy alone.
    /// </summary>
    internal static List<UsableWindow> NotClear(ConditionsSnapshot? snapshot, Thresholds t, DateTime duskUtc, DateTime dawnUtc)
    {
        if (snapshot is null)
            return new List<UsableWindow>();

        var hours = snapshot.Hours
            .GroupBy(h => h.HourStartUtc).Select(g => g.Last())          // an hour listed twice counts once, as in the verdict
            .OrderBy(h => h.HourStartUtc)
            .ToList();
        var cuts = hours.Where(h => !IsClear(h, t)).Select(h => new UsableWindow(h.HourStartUtc, h.HourStartUtc + Hour)).ToList();

        var inNight = hours.Where(h => h.HourStartUtc + Hour > duskUtc && h.HourStartUtc < dawnUtc).ToList();
        if (inNight.Count == 0)
            return cuts;

        var from = duskUtc;
        foreach (var hour in inNight)
        {
            if (hour.HourStartUtc > from)
                cuts.Add(new UsableWindow(from, hour.HourStartUtc));
            from = Max(from, hour.HourStartUtc + Hour);
        }

        if (from < dawnUtc)
            cuts.Add(new UsableWindow(from, dawnUtc));
        return cuts.OrderBy(c => c.StartUtc).ToList();
    }

    private static Verdict VerdictFor(List<Slot> slots, TimeSpan night, Thresholds t)
    {
        var covered = slots.Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.End - s.Start));
        var missing = night - covered > TimeSpan.Zero ? night - covered : TimeSpan.Zero;

        // Longest run of consecutive clear slots; a gap in the forecast ends a run.
        TimeSpan best = TimeSpan.Zero, run = TimeSpan.Zero;
        DateTime? bestStart = null, bestEnd = null, runStart = null;
        Slot? previous = null;
        foreach (var slot in slots)
        {
            if (!slot.Clear)
            {
                run = TimeSpan.Zero;
                runStart = null;
            }
            else
            {
                if (previous is not { Clear: true } p || p.End != slot.Start)
                {
                    run = TimeSpan.Zero;
                    runStart = slot.Start;
                }

                run += slot.End - slot.Start;
                if (run > best)
                {
                    best = run;
                    bestStart = runStart;
                    bestEnd = slot.End;
                }
            }

            previous = slot;
        }

        var level = best >= TimeSpan.FromHours(t.GoClearHours) ? VerdictLevel.Go
            : best >= TimeSpan.FromHours(t.MarginalClearHours) ? VerdictLevel.Marginal
            : VerdictLevel.NoGo;

        var reasons = new List<string>();
        if (best > TimeSpan.Zero)
            reasons.Add($"Longest clear stretch {Format(best.TotalHours)} h (cloud {t.ClearCloudMaxPercent:0}% or less)");
        else if (slots.Count > 0)
            reasons.Add($"No clear hours (cloud above {t.ClearCloudMaxPercent:0}%)");
        var rainy = slots.Where(s => s.Hour.PrecipitationMm >= t.RainNotClearMm)
            .Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.End - s.Start));
        if (rainy > TimeSpan.Zero)
            reasons.Add($"Rain in {Format(rainy.TotalHours)} h of the night ({t.RainNotClearMm.ToString("0.0", CultureInfo.InvariantCulture)} mm an hour or more counts as not clear)");
        if (missing >= TimeSpan.FromMinutes(ConditionsRules.ReportMissingForecastMinutes))
            reasons.Add($"{Format(missing.TotalHours)} h of the night have no forecast and count as not clear");

        var clear = slots.Where(s => s.Clear).Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.End - s.Start));
        return new Verdict(level, best.TotalHours, bestStart, bestEnd, missing.TotalHours, reasons, clear.TotalHours);
    }

    private static List<WeatherWarning> WarningsFor(List<Slot> slots, Thresholds t)
    {
        var warnings = new List<WeatherWarning>();

        var windy = slots.Where(s => s.Hour.WindSpeedMs >= t.WindWarningMs).ToList();
        if (windy.Count > 0)
            warnings.Add(new WeatherWarning(
                WarningKind.Wind,
                $"Wind {Format(windy.Max(s => s.Hour.WindSpeedMs))} m/s (warning from {Format(t.WindWarningMs)} m/s)",
                windy[0].Hour.HourStartUtc));

        var gusty = slots.Where(s => s.Hour.GustMs >= t.GustWarningMs).ToList();
        if (gusty.Count > 0)
            warnings.Add(new WeatherWarning(
                WarningKind.Gust,
                $"Gusts {Format(gusty.Max(s => s.Hour.GustMs!.Value))} m/s (warning from {Format(t.GustWarningMs)} m/s)",
                gusty[0].Hour.HourStartUtc));

        // With a dew point the spread to the air temperature decides; without one, the humidity rule stays.
        var dewy = slots.Where(s => s.Hour.DewPointC is not null
            && s.Hour.TemperatureC - s.Hour.DewPointC.Value <= t.DewSpreadWarningC).ToList();
        if (dewy.Count > 0)
            warnings.Add(new WeatherWarning(
                WarningKind.Dew,
                $"Air temperature within {Format(t.DewSpreadWarningC)} C of the dew point (dew risk)",
                dewy[0].Hour.HourStartUtc));

        var damp = slots.Where(s => s.Hour.DewPointC is null && s.Hour.HumidityPercent >= t.DewHumidityPercent).ToList();
        if (damp.Count > 0)
            warnings.Add(new WeatherWarning(
                WarningKind.Dew,
                $"Humidity {damp.Max(s => s.Hour.HumidityPercent).ToString("0", CultureInfo.InvariantCulture)}% (dew risk)",
                damp[0].Hour.HourStartUtc));

        return warnings;
    }

    private static string Format(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}

