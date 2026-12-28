using System.Globalization;
using Planner.Data;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core;

/// <summary>The weather icon of a night in the week strip (#98): from the mean cloud over its dark hours; None without a rating.</summary>
public enum SkyKind { None, Clear, Partly, Overcast }

/// <summary>
/// One night of the week strip as ready-made text. Rating is null when there is no forecast for that night. MoonShort is the Moon
/// in a few words (% lit and Moon-free hours); whether broadband is possible is decided per target (#76), so the night has no mode.
/// MoonLimitsBroadband is true when the Moon blocks broadband near it for part of the dark. Outlook is the engine's call that the
/// night is too far past the forecast's issue to be trusted (#138); OutlookReason says why. Strip is the night's cloud from sunset
/// to sunrise for Weather's week ahead (#235); null when no forecast reaches the night. OldForecast: the forecast reaches the night but is too old to rate
/// it (#485).
/// </summary>
public sealed record WeekNightRow(
    DateOnly Date,
    string DateLabel,
    string? Rating,
    string? ClearText,
    string DarkText,
    string MoonText,
    string MoonShort,
    bool Outlook,
    bool Warning,
    double MoonFreeHours = 0.0,
    string? SeeingText = null,
    SkyKind Sky = SkyKind.None,
    double ClearFraction = 0.0,
    double MoonIlluminationPercent = 0.0,
    bool MoonLimitsBroadband = false,
    int? WeatherScore = null,
    string? OutlookReason = null,
    NightStrip? Strip = null,
    bool IsToday = false,
    bool OldForecast = false);

/// <summary>
/// The seven nights from the planned one: rating, clear hours, dark hours and the Moon. Ratings
/// are the Conditions verdict of each night, so tonight's always matches the Conditions screen. Nights too far past the forecast's
/// issue are marked as an outlook, as the engine decides (Thresholds.OutlookAfterDays).
/// </summary>
public sealed record WeekScreen(IReadOnlyList<WeekNightRow> Rows, string? Note)
{
    public const int Nights = 7;

    /// <summary>
    /// The mean seeing over the dark hours of a night, in arcseconds (from 7Timer! levels), weighted by how long each
    /// 3-hour block overlaps them. Null when there is no seeing forecast or it covers less than half of the dark hours.
    /// </summary>
    internal static string? SeeingFor(SeeingSnapshot? seeing, NightSummary night) =>
        SeeingWeights(seeing, night) is { } weights ? SevenTimerScale.MeanArcsec(weights) : null;

    /// <summary>The mean seeing level (1 best to 8 worst) over the dark hours, with the same coverage rule as the arcseconds.</summary>
    internal static double? SeeingMeanLevel(SeeingSnapshot? seeing, NightSummary night) =>
        SeeingWeights(seeing, night) is { } weights ? weights.Sum(w => w.Hours * w.Level) / weights.Sum(w => w.Hours) : null;

    private static List<(double Hours, int Level)>? SeeingWeights(SeeingSnapshot? seeing, NightSummary night)
    {
        if (seeing is null || night is not { DuskUtc: { } dusk, DawnUtc: { } dawn })
            return null;

        var weights = new List<(double Hours, int Level)>();
        foreach (var point in seeing.Points)
        {
            var from = point.StartUtc > dusk ? point.StartUtc : dusk;
            var to = point.EndUtc < dawn ? point.EndUtc : dawn;
            if (to > from)
                weights.Add(((to - from).TotalHours, point.Seeing));
        }

        return weights.Sum(w => w.Hours) * 2 < (dawn - dusk).TotalHours ? null : weights;
    }

    /// <summary>The longest clear stretch as a share of the dark hours: the measure behind the rating, the bar and the icon.</summary>
    private static double ClearShare(Verdict verdict, double darkHours) =>
        darkHours <= 0 ? 0.0 : Math.Clamp(verdict.LongestClearHours / darkHours, 0.0, 1.0);

    /// <summary>
    /// The icon of a night, from the same clear stretch as its rating (#100): clear when it covers at least three quarters of the
    /// dark, partly when there is any, overcast when there is none. The mean cloud is not used, so icon and rating cannot disagree.
    /// </summary>
    private static SkyKind SkyFor(double clearShare) =>
        clearShare >= 0.75 ? SkyKind.Clear : clearShare > 0 ? SkyKind.Partly : SkyKind.Overcast;

    public static WeekScreen From(PlanResult result)
    {
        // The strip starts tonight and stays put while the owner looks at other nights inside it; only a night outside it moves the strip.
        var planned = result.Plan.Night.Night.LocalDate;
        var tonight = NightClock.Tonight(result.Site, result.Now).LocalDate;
        var first = planned >= tonight && planned < tonight.AddDays(Nights) ? tonight : planned;
        var snapshot = result.Forecast?.Snapshot;
        var nights = Enumerable.Range(0, Nights).Select(i => NightClock.ForLocalDate(result.Site, first.AddDays(i))).ToList();
        var number = CultureInfo.InvariantCulture;

        var rows = WeekPlanner.Outlook(result.Site, nights, snapshot, result.Limits).Select(night =>
        {
            // A night the forecast does not reach at all has no rating (the engine would call it No-go for want of clear hours).
            var verdict = night.Conditions.Verdict is { } v && v.MissingHours >= night.DarkHours - 0.05 && night.DarkHours > 0 ? null : night.Conditions.Verdict;
            var moon = night.Summary.Moon;
            var hasNight = night.Summary.DuskUtc is not null;
            return new WeekNightRow(
                night.LocalDate,
                night.LocalDate.ToString("ddd d MMM", number),
                verdict is null ? null : verdict.Level switch { VerdictLevel.Go => "Go", VerdictLevel.Marginal => "Marginal", _ => "No-go" },
                verdict is null ? null : $"{verdict.TotalClearHours.ToString("0.0", number)} h clear",
                $"{night.DarkHours.ToString("0.0", number)} h dark",
                $"{moon.IlluminationPercent.ToString("0", number)}% {moon.PhaseName}, Moon-free {night.MoonFreeDarkHours.ToString("0.0", number)} h",
                !hasNight ? "" : $"Moon {moon.IlluminationPercent.ToString("0", number)}%, {night.MoonFreeDarkHours.ToString("0.0", number)} h free",
                verdict is not null && night.IsOutlook,
                night.Conditions.Warnings.Count > 0,
                night.MoonFreeDarkHours,
                SeeingFor(result.Seeing?.Snapshot, night.Summary) is { } arcsec ? $"Seeing {arcsec}" : null,
                verdict is null ? SkyKind.None : SkyFor(ClearShare(verdict, night.DarkHours)),
                verdict is null ? 0.0 : ClearShare(verdict, night.DarkHours),
                moon.IlluminationPercent,
                night.MoonLimitsBroadband,
                // The same weather score as Today's for its night (#131): from the longest clear stretch, less a point per warning.
                verdict is null ? null : Favourability.Weather(verdict.LongestClearHours, night.Conditions.Warnings.Count),
                verdict is null ? null : night.OutlookReason,
                verdict is null && !night.Conditions.ForecastOld ? null : WeatherNight.Strip(night.Summary, snapshot, result.Limits, result.Site.TimeZone, result.Models?.Snapshot),
                night.LocalDate == tonight,
                night.Conditions.ForecastOld);
        }).ToList();

        return new WeekScreen(rows,
            snapshot is null ? "No forecast: the week shows the astronomy only"
            : rows.Any(r => r.OldForecast) ? "Old forecast: no night is rated until a new one arrives" : null);
    }
}
