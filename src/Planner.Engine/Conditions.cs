namespace Planner.Engine;

/// <summary>
/// Weather for exactly one hour starting at HourStartUtc, as handed to the engine (never fetched by it). A source
/// with coarser steps, such as the later days of a MET Norway forecast, must be expanded to hourly entries by the
/// adapter. The cloud layers, wind direction, pressure and fog are only shown (Today, Weather); no rule of the engine reads them.
/// </summary>
public sealed record HourlyConditions(
    DateTime HourStartUtc,
    double CloudCoverPercent,
    double TemperatureC,
    double HumidityPercent,
    double WindSpeedMs,
    double PrecipitationMm = 0.0,
    double? GustMs = null,
    double? DewPointC = null,
    double? CloudLowPercent = null,
    double? CloudMidPercent = null,
    double? CloudHighPercent = null,
    double? WindFromDeg = null,
    double? PressureHpa = null,
    double? FogPercent = null);

/// <summary>
/// The hours of a forecast and, when the source says, when it was issued (so Preflight can judge its age). IsOld is set by
/// <see cref="JudgedAt"/>: the engine has no clock of its own.
/// </summary>
public sealed record ConditionsSnapshot(IReadOnlyList<HourlyConditions> Hours, DateTime? IssuedAtUtc = null, bool IsOld = false)
{
    /// <summary>
    /// The snapshot as it counts at a time: old once it was issued more than <see cref="Thresholds.ForecastUsableHours"/> ago (#485),
    /// the age at which Preflight fails it. Without an issue time the age is unknown, which Preflight warns about.
    /// </summary>
    public ConditionsSnapshot JudgedAt(DateTime nowUtc, Thresholds thresholds) =>
        this with { IsOld = IssuedAtUtc is { } issued && (nowUtc - issued).TotalHours > thresholds.ForecastUsableHours };
}

public enum VerdictLevel { Go, Marginal, NoGo }

/// <summary>
/// The Go / Marginal / No-go call for a Night, with its reasons. It never changes the ranking.
/// The longest clear stretch is given in UTC for the edges to render in local time. The level rests on the longest stretch; the
/// screens say the total clear hours, the same measure as a target's usable hours (#277).
/// </summary>
public sealed record Verdict(
    VerdictLevel Level,
    double LongestClearHours,
    DateTime? LongestClearStartUtc,
    DateTime? LongestClearEndUtc,
    double MissingHours,
    IReadOnlyList<string> Reasons,
    double TotalClearHours = 0.0);

public enum WarningKind { Wind, Dew, Gust }

/// <summary>A critical warning, shown in Basic as well as Pro (COND-005).</summary>
public sealed record WeatherWarning(WarningKind Kind, string Message, DateTime FirstHourUtc);

/// <summary>
/// Without a snapshot WeatherAvailable is false and the plan rests on astronomy alone. ForecastOld: the snapshot reaches the night but is
/// too old to rate it (#485), so there is no Verdict. Its warnings stay, and its hours that are not clear still leave the usable windows:
/// an old forecast may hold something back, never recommend a night.
/// </summary>
public sealed record ConditionsReport(bool WeatherAvailable, Verdict? Verdict, IReadOnlyList<WeatherWarning> Warnings, bool ForecastOld = false)
{
    public static ConditionsReport NotAvailable { get; } = new(false, null, Array.Empty<WeatherWarning>());
}

/// <summary>The v1 thresholds, kept in one place (docs/v1-thresholds.md). Not user-editable in v1.</summary>
public static class ConditionsRules
{
    public const double ClearCloudMaxPercent = 30.0;
    public const double GoClearHours = 4.0;
    public const double MarginalClearHours = 2.0;
    public const double WindWarningMs = 8.0;
    public const double GustWarningMs = 12.0;

    /// <summary>An hour with at least this much rain (mm in that hour) is not clear, whatever the cloud cover.</summary>
    public const double RainNotClearMm = 0.2;

    /// <summary>Air temperature this close to the dew point (degrees C) or closer is a dew risk.</summary>
    public const double DewSpreadWarningC = 2.0;
    public const double DewHumidityPercent = 95.0;

    /// <summary>Night time without a forecast is only mentioned in the reasons from this many minutes.</summary>
    public const double ReportMissingForecastMinutes = 3.0;

    /// <summary>
    /// A night whose dusk is more than this many whole days after the forecast was issued is an outlook, not a forecast (#138):
    /// forecast skill drops after about day 3, and MET Norway thins to 6-hourly steps further out.
    /// </summary>
    public const int OutlookAfterDays = 3;

    /// <summary>
    /// A clear hour: cloud at or under the clear limit and less rain than spoils an hour. The verdict, the usable windows and the
    /// hourly table (#136) share it.
    /// </summary>
    public static bool IsClear(HourlyConditions hour, Thresholds t) =>
        hour.CloudCoverPercent <= t.ClearCloudMaxPercent && hour.PrecipitationMm < t.RainNotClearMm;
}
