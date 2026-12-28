using System.Globalization;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core;

/// <summary>One figure of the Today layout: a label, the value, its unit and one line saying what it covers.</summary>
public sealed record TonightTile(string Label, string Value, string Unit, string Detail, TileGauge? Gauge = null);

/// <summary>
/// A tile drawn as a bar (#98): Fill 0 to 1 along its scale, the limit the verdict uses at Limit on the same scale (none for the
/// Seeing and the Moon), and the level that colours it (none for the Moon, which is not good or bad by itself).
/// </summary>
public sealed record TileGauge(double Fill, double? Limit, SignalLevel? Level, double? Now = null);

/// <summary>One forecast hour of the cloud strip, from sunset to sunrise: its local hour, cloud cover, level and whether it is in the dark.</summary>
public sealed record CloudHour(string Label, double CloudPercent, SignalLevel Level, bool Dark);

/// <summary>One of the best targets for the night, ready to show and to open on the Pick stage.</summary>
public sealed record BestPick(string Id, string Title, string Subtitle, string Hours, string Mode, bool ActiveProject, string Window = "", string ScoreText = "",
    TrafficScore? Score = null, string? ScoreExtra = null);

/// <summary>
/// One traffic-light signal of Today: a 0 to 10 score and its level, or no score (grey) with the reason in Detail. The scores are
/// the engine's (<see cref="Favourability"/>); this only gathers their inputs.
/// </summary>
public sealed record TrafficScore(string Label, int? Value, SignalLevel? Level, string Detail);

/// <summary>Why a stretch of the night is or is not usable for the picked target (#135).</summary>
public enum AvailabilityCause
{
    Usable,
    Twilight,
    BelowHorizon,
    BelowLimit,
    Moon,
    ShortWindow,
    /// <summary>The sky allows it, but the forecast hour is not clear, or a forecast that reaches the night does not give it (#136, #178, #251).</summary>
    Cloud,
}

/// <summary>One stretch of a strip, with its level and, on a target's strip, why it is (or is not) usable (#135).</summary>
public sealed record AvailabilityCell(double From, double To, SignalLevel Level, AvailabilityCause? Cause = null)
{
    /// <summary>The cause in words, for the strip's tooltip and the spoken text; null for a strip that does not carry causes.</summary>
    public string? CauseText(string? limitLabel = null) => Cause switch
    {
        AvailabilityCause.Usable => "usable",
        AvailabilityCause.Twilight => "twilight: the Sun is not yet 18 degrees down",
        AvailabilityCause.BelowHorizon => "below the horizon",
        AvailabilityCause.BelowLimit => limitLabel switch
        {
            { Length: > 0 } limit when limit.StartsWith("horizon profile", StringComparison.Ordinal) => $"up, but under the {limit}",
            { Length: > 0 } limit => $"up, but under {limit}",
            _ => "up, but under the minimum altitude",
        },
        AvailabilityCause.Moon => "the Moon blocks broadband",
        AvailabilityCause.ShortWindow => "up and dark, but the window is shorter than the 60 minutes that count",
        AvailabilityCause.Cloud => "the forecast hour is not clear",
        _ => null,
    };
}

/// <summary>
/// The picked target through the night: green usable, yellow up but not usable, red below the horizon. Axis as the pick chart.
/// LimitLabel names the minimum altitude or horizon a BelowLimit cell is under.
/// </summary>
public sealed record AvailabilityStrip(string StartLabel, string EndLabel, IReadOnlyList<AvailabilityCell> Cells, string? LimitLabel = null);

public static class Tonight
{
    /// <summary>
    /// The weather, seeing and target signals for the planned night and the picked target. The target's is its Score out of ten
    /// (#276), with its usable hours as the line under it.
    /// </summary>
    public static IReadOnlyList<TrafficScore> Scores(PlanResult result, PickRow? picked)
    {
        var number = CultureInfo.InvariantCulture;
        var night = result.Plan.Night;

        TrafficScore Scored(string label, int score, string detail) => new(label, score, Favourability.Level(score), detail);

        // Weather: no forecast, or one that does not reach the night at all, gives no score.
        TrafficScore weather;
        var verdict = result.Plan.Conditions.Verdict;
        var dark = night is { DuskUtc: { } d0, DawnUtc: { } d1 } ? (d1 - d0).TotalHours : 0.0;
        if (verdict is null || (dark > 0 && verdict.MissingHours >= dark - 0.05))
        {
            weather = new TrafficScore("Weather", null, null,
                result.Plan.Conditions.ForecastOld ? $"old forecast: {OldForecast.Text(result)}" : "no forecast");
        }
        else
        {
            var warnings = result.Plan.Conditions.Warnings.Count;
            var text = $"{verdict.TotalClearHours.ToString("0.0", number)} h clear" + (warnings == 0 ? "" : $", {warnings} warning{(warnings == 1 ? "" : "s")}");
            weather = Scored("Weather", Favourability.Weather(verdict.LongestClearHours, warnings), text);
        }

        TrafficScore seeing;
        if (result.Seeing is null)
            seeing = new TrafficScore("Seeing", null, null, "seeing not asked for");
        else if (result.Seeing.Snapshot is null)
            seeing = new TrafficScore("Seeing", null, null, "seeing not available");
        else if (WeekScreen.SeeingMeanLevel(result.Seeing.Snapshot, night) is { } level)
            seeing = Scored("Seeing", Favourability.Seeing(level), WeekScreen.SeeingFor(result.Seeing.Snapshot, night)!);
        else
            seeing = new TrafficScore("Seeing", null, null, "the seeing forecast does not cover this night");

        TrafficScore target;
        var engine = picked is null ? null : result.Plan.Picks.FirstOrDefault(p => p.Target.Id == picked.Id);
        target = engine is null ? new TrafficScore("Target", null, null, "no target picked") : AvailabilityScore(engine);
        // #276 (D3): one x / 10 per target. The value and colour are its Score, as on its row and Today card; the line keeps the hours.
        if (engine is not null && picked?.ScoreMeter is { Value: { } score } meter)
            target = target with { Value = score, Level = meter.Level };

        return new[] { weather, seeing, target };
    }

    /// <summary>The target-availability signal of one pick: 10 times its usable hours over 6 hours, at most 10.</summary>
    public static TrafficScore AvailabilityScore(Pick pick)
    {
        var score = Favourability.Availability(pick.UsableHours);
        return new TrafficScore("Target", score, Favourability.Level(score),
            $"{pick.Target.Id}: {pick.UsableHours.ToString("0.0", CultureInfo.InvariantCulture)} h usable");
    }

    /// <summary>Through the night for the picked target, hour by hour on the pick chart's axis; null without a pick.</summary>
    public static AvailabilityStrip? Availability(PickRow? picked) => picked?.Strip;

    /// <summary>
    /// The strip of one pick. With the plan, a stretch the sky allows but the forecast rules out is named cloud (#251), by the same
    /// hour test as the keogram and the hourly table; without it the strip is the astronomy alone.
    /// </summary>
    public static AvailabilityStrip? Availability(PickTimeline? timeline, PlanResult? result = null, Pick? pick = null)
    {
        if (timeline is null)
            return null;

        var clouded = result is null ? null : NotClear(result.Forecast?.Snapshot, result.Limits, result.Plan.Night);
        var times = pick?.Sky?.TimesUtc;
        var target = timeline.Chart.Target;
        var cells = target.Zip(target.Skip(1), (a, b) =>
        {
            var x = (a.X + b.X) / 2;
            var cause = CauseAt(timeline, x, (a.Y + b.Y) / 2);
            if (clouded is not null && times is { Count: > 1 })
                cause = WithForecast(cause, clouded(times[0] + (times[^1] - times[0]) * x));
            return new AvailabilityCell(a.X, b.X, LevelOf(cause), cause);
        }).ToList();

        // The bar runs from sunset to sunrise, wider than the dark window the Timeline names; its ends say so (#89).
        return new AvailabilityStrip("Sunset " + timeline.StartLabel, "Sunrise " + timeline.EndLabel, cells, timeline.Chart.LimitLabel);
    }

    /// <summary>
    /// Why the target is or is not usable at one moment of the chart axis (#135), in the order the engine rules it out: below the
    /// horizon, then twilight, under the limit, the Moon (broadband), and what is left is a window too short to count (PICK-003).
    /// The strip and the hourly table (#136) share it, so they never disagree.
    /// </summary>
    internal static AvailabilityCause CauseAt(PickTimeline timeline, double x, double altitude)
    {
        static bool In(double x, double from, double to) => x >= from && x <= to;
        var limit = timeline.Chart.Limit;

        // The limit (minimum altitude or horizon mask) at a moment: the nearest sample of the chart's limit line.
        double? LimitAt(double at) => limit.Count == 0 ? null : limit.MinBy(p => Math.Abs(p.X - at))!.Y;

        return timeline.Bands.Any(u => u.Kind == BandKind.Usable && In(x, u.From, u.To)) ? AvailabilityCause.Usable
            : altitude <= 0 ? AvailabilityCause.BelowHorizon
            : timeline.Twilight.Any(t => In(x, t.From, t.To)) ? AvailabilityCause.Twilight
            : LimitAt(x) is { } floor && altitude < floor ? AvailabilityCause.BelowLimit
            : timeline.Bands.Any(m => m.Kind == BandKind.MoonBlocked && In(x, m.From, m.To)) ? AvailabilityCause.Moon
            : AvailabilityCause.ShortWindow;
    }

    /// <summary>
    /// Whether the forecast rules out the hour a moment falls in, as the engine takes it out of the usable windows (#77, #178): an hour
    /// it gives that is not clear, or a dark hour it does not give when it reaches the night at all. No forecast, or one that does not
    /// reach the night, rules nothing out. The strip, the keogram and the hourly table share it (#251).
    /// </summary>
    internal static Func<DateTime, bool> NotClear(ConditionsSnapshot? forecast, Thresholds limits, NightSummary night)
    {
        if (forecast is null)
            return _ => false;

        var hours = forecast.Hours.GroupBy(h => h.HourStartUtc).ToDictionary(g => g.Key, g => g.Last());
        var reaches = night is { DuskUtc: { } dusk, DawnUtc: { } dawn } && hours.Keys.Any(h => h.AddHours(1) > dusk && h < dawn);
        return utc =>
        {
            var hour = new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);
            return hours.TryGetValue(hour, out var h)
                ? !ConditionsRules.IsClear(h, limits)
                : reaches && utc >= night.DuskUtc && utc <= night.DawnUtc;
        };
    }

    /// <summary>The sky's cause, or cloud where the sky leaves only a window too short and the forecast rules the hour out.</summary>
    internal static AvailabilityCause WithForecast(AvailabilityCause cause, bool notClear) =>
        cause == AvailabilityCause.ShortWindow && notClear ? AvailabilityCause.Cloud : cause;

    /// <summary>Green usable, red below the horizon, yellow up but not usable.</summary>
    internal static SignalLevel LevelOf(AvailabilityCause cause) => cause switch
    {
        AvailabilityCause.Usable => SignalLevel.Green,
        AvailabilityCause.BelowHorizon => SignalLevel.Red,
        _ => SignalLevel.Yellow,
    };

    /// <summary>
    /// Seeing, cloud, rain, wind and gusts, the smallest gap to the dew point and the Moon for the dark hours of the planned
    /// night. Anything the forecast does not give is a dash with the reason, never a guess.
    /// </summary>
    public static IReadOnlyList<TonightTile> Tiles(PlanResult result)
    {
        var night = result.Plan.Night;
        var number = CultureInfo.InvariantCulture;
        var tiles = new List<TonightTile>();

        // Hours of the forecast that overlap the dark, with how much of each hour is inside it.
        var inDark = new List<(HourlyConditions Hour, double Hours)>();
        if (night is { DuskUtc: { } dusk, DawnUtc: { } dawn } && result.Forecast?.Snapshot is { } snapshot)
            foreach (var hour in snapshot.Hours)
            {
                var from = hour.HourStartUtc > dusk ? hour.HourStartUtc : dusk;
                var to = hour.HourStartUtc.AddHours(1) < dawn ? hour.HourStartUtc.AddHours(1) : dawn;
                if (to > from)
                    inDark.Add((hour, (to - from).TotalHours));
            }

        TonightTile Weather(string label, string unit, string detail, Func<(string Text, TileGauge Gauge)?> value)
        {
            if (inDark.Count == 0)
                return new TonightTile(label, "-", unit, "no forecast");
            return value() is { } shown ? new TonightTile(label, shown.Text, unit, detail, shown.Gauge) : new TonightTile(label, "-", unit, "not in the forecast");
        }

        // The gauges are drawn against the limits the verdict uses (#98), on scales that put each limit inside the bar.
        var limits = result.Limits;
        static double Share(double value, double full) => Math.Clamp(value / full, 0.0, 1.0);

        // Seeing
        if (result.Seeing is null)
            tiles.Add(new TonightTile("Seeing", "-", "arcsec", "seeing not asked for"));
        else if (result.Seeing.Snapshot is null)
            tiles.Add(new TonightTile("Seeing", "-", "arcsec", $"not available: {result.Seeing.Problem ?? "no forecast"}"));
        else if (WeekScreen.SeeingFor(result.Seeing.Snapshot, night) is { } arcsec && WeekScreen.SeeingMeanLevel(result.Seeing.Snapshot, night) is { } mean)
        {
            // The same arcsecond score as the Seeing signal (#102), so the gauge and the signal never disagree.
            var score = Favourability.Seeing(Math.Round(mean, 6));
            tiles.Add(new TonightTile("Seeing", Compact(arcsec), "arcsec", "mean over the dark hours",
                new TileGauge(score / 10.0, null, Favourability.Level(score))));
        }
        else
            tiles.Add(new TonightTile("Seeing", "-", "arcsec", "the seeing forecast does not cover this night"));

        tiles.Add(Weather("Cloud", "% mean", "mean over the dark hours", () =>
        {
            var cloud = inDark.Sum(h => h.Hour.CloudCoverPercent * h.Hours) / inDark.Sum(h => h.Hours);
            return (cloud.ToString("0", number), new TileGauge(cloud / 100.0, limits.ClearCloudMaxPercent / 100.0, CloudLevel(cloud, limits)));
        }));
        tiles.Add(Weather("Rain", "mm", "in the dark hours", () =>
        {
            var rain = inDark.Sum(h => h.Hour.PrecipitationMm * h.Hours);
            var full = 10 * limits.RainNotClearMm;
            return (rain.ToString("0.0", number),
                new TileGauge(Share(rain, full), limits.RainNotClearMm / full, rain < limits.RainNotClearMm ? SignalLevel.Green : SignalLevel.Red));
        }));
        // Without a gust in any dark hour the tile shows the wind alone, not a dash that reads as missing data (#91).
        var gusty = inDark.Count == 0 || inDark.Any(h => h.Hour.GustMs is not null);
        tiles.Add(Weather(gusty ? "Wind / gust" : "Wind", "m/s", "highest in the dark hours", () =>
        {
            var wind = inDark.Max(h => h.Hour.WindSpeedMs);
            var gusts = inDark.Where(h => h.Hour.GustMs is not null).ToList();
            double? gust = gusts.Count == 0 ? null : gusts.Max(h => h.Hour.GustMs!.Value);
            var calm = wind < limits.WindWarningMs && (gust is null || gust < limits.GustWarningMs);
            return (gust is { } g ? $"{wind.ToString("0", number)} / {g.ToString("0", number)}" : wind.ToString("0", number),
                new TileGauge(Share(wind, 2 * limits.WindWarningMs), 0.5, calm ? SignalLevel.Green : SignalLevel.Yellow));
        }));
        tiles.Add(Weather("Dew margin", "°C", "smallest gap to the dew point", () =>
        {
            var gaps = inDark.Where(h => h.Hour.DewPointC is not null).Select(h => h.Hour.TemperatureC - h.Hour.DewPointC!.Value).ToList();
            if (gaps.Count == 0)
                return null;
            var gap = gaps.Min();
            return (gap.ToString("0.0", number),
                new TileGauge(Share(gap, 4 * limits.DewSpreadWarningC), 0.25, gap > limits.DewSpreadWarningC ? SignalLevel.Green : SignalLevel.Yellow));
        }));
        tiles.Add(new TonightTile("Moon", night.Moon.IlluminationPercent.ToString("0", number), "% lit", night.Moon.PhaseName,
            new TileGauge(night.Moon.IlluminationPercent / 100.0, null, null)));
        return tiles;
    }

    /// <summary>
    /// The tiles with a "now" mark on each gauge (#388): where the forecast hour holding <paramref name="atUtc"/> sits on the same
    /// scale as the night's value, so the bar shows the night and the mark the present (or the hour pointed at on the dial). A tile the
    /// forecast does not reach at that moment, and the Moon, take no mark.
    /// </summary>
    public static IReadOnlyList<TonightTile> WithNow(IReadOnlyList<TonightTile> tiles, PlanResult result, DateTime atUtc)
    {
        var limits = result.Limits;
        static double Share(double value, double full) => Math.Clamp(value / full, 0.0, 1.0);
        var hour = result.Forecast?.Snapshot?.Hours.FirstOrDefault(h => atUtc >= h.HourStartUtc && atUtc < h.HourStartUtc.AddHours(1));
        var block = result.Seeing?.Snapshot?.Points.FirstOrDefault(p => atUtc >= p.StartUtc && atUtc < p.EndUtc);

        double? Mark(string label) => label switch
        {
            "Seeing" => block is null ? null : Favourability.Seeing(block.Seeing) / 10.0,
            "Cloud" => hour is null ? null : Math.Clamp(hour.CloudCoverPercent / 100.0, 0, 1),
            "Rain" => hour is null ? null : Share(hour.PrecipitationMm, 10 * limits.RainNotClearMm),
            "Wind" or "Wind / gust" => hour is null ? null : Share(hour.WindSpeedMs, 2 * limits.WindWarningMs),
            "Dew margin" => hour?.DewPointC is { } dew ? Share(hour.TemperatureC - dew, 4 * limits.DewSpreadWarningC) : null,
            _ => null,
        };

        return tiles.Select(t => t.Gauge is { } g && Mark(t.Label) is { } now ? t with { Gauge = g with { Now = now } } : t).ToList();
    }

    /// <summary>
    /// What Today says in place of the best targets when the planned night has none (#77): the first later night of the week rated Go,
    /// else Marginal, with its clear hours; or that the forecast week has no good night.
    /// </summary>
    public static string NextGoodNight(WeekScreen week, DateOnly planned)
    {
        var next = NextGoodNightRow(week, planned);
        return next is null
            ? week.Rows.Any(r => r.OldForecast) ? "The forecast is too old to name the next good night." : "No good night in the forecast week."
            : $"Next good night: {next.DateLabel}, {next.Rating}{(next.Outlook ? " (outlook)" : "")}, {next.ClearText}.";
    }

    /// <summary>The night the sentence above names (#381), for a button that goes there; null when the week has none.</summary>
    public static WeekNightRow? NextGoodNightRow(WeekScreen week, DateOnly planned)
    {
        var later = week.Rows.Where(r => r.Date > planned).ToList();
        return later.FirstOrDefault(r => r.Rating == "Go") ?? later.FirstOrDefault(r => r.Rating == "Marginal");
    }

    /// <summary>Clear up to the clear limit, fair up to twice it, poor above (the cloud gauge, the cloud strip and the week's sky).</summary>
    internal static SignalLevel CloudLevel(double cloudPercent, Thresholds limits) =>
        cloudPercent <= limits.ClearCloudMaxPercent ? SignalLevel.Green
        : cloudPercent <= 2 * limits.ClearCloudMaxPercent ? SignalLevel.Yellow
        : SignalLevel.Red;

    /// <summary>The forecast hours from sunset to sunrise of the planned night, for the cloud strip under the headline (#98).</summary>
    public static IReadOnlyList<CloudHour> CloudHours(PlanResult result)
    {
        var night = result.Plan.Night;
        if (night.Twilight is not { } twilight || result.Forecast?.Snapshot is not { } snapshot)
            return Array.Empty<CloudHour>();

        var zone = TimeZoneInfo.FindSystemTimeZoneById(result.Site.TimeZone);
        return snapshot.Hours
            .Where(h => h.HourStartUtc.AddHours(1) > twilight.SunsetUtc && h.HourStartUtc < twilight.SunriseUtc)
            .Select(h => new CloudHour(
                TimeZoneInfo.ConvertTimeFromUtc(h.HourStartUtc, zone).ToString("HH", CultureInfo.InvariantCulture),
                h.CloudCoverPercent,
                CloudLevel(h.CloudCoverPercent, result.Limits),
                night is { DuskUtc: { } dusk, DawnUtc: { } dawn } && h.HourStartUtc.AddHours(1) > dusk && h.HourStartUtc < dawn))
            .ToList();
    }

    /// <summary>"under 0.5 arcsec" as "<0.5", "over 2.5 arcsec" as ">2.5", "1.25 arcsec or more" as "1.25+", a range without the unit.</summary>
    private static string Compact(string arcsec) =>
        arcsec.StartsWith("under ") ? "<" + arcsec[6..^7]
        : arcsec.StartsWith("over ") ? ">" + arcsec[5..^7]
        : arcsec.EndsWith(" arcsec or more") ? arcsec[..^15] + "+"
        : arcsec[..^7];

    /// <summary>
    /// The first <paramref name="count"/> picks, with the Project behind each when there is one. Targets of an Active Project that
    /// still needs hours (or has no hour goals) come first; inside each group the order is the Score order of the Pick stage. This is
    /// Pick's own rule (#249), so the cards are the top of Pick's unfiltered list.
    /// </summary>
    public static IReadOnlyList<BestPick> Best(PlanResult result, PickScreen picks, int count = 3)
    {
        bool NeedsWork(PickRow row) => result.Plan.Picks.FirstOrDefault(p => p.Target.Id == row.Id) is { } pick && PickText.IsLifted(pick);

        // Only targets with usable time under the forecast are offered (#77): on an overcast night the list is empty, and Today says
        // which night is next instead. A target the Rig has no filter for is never one of the best (#487).
        bool Usable(PickRow row) => row.NeedsFilter is null && result.Plan.Picks.FirstOrDefault(p => p.Target.Id == row.Id) is { UsableHours: > 0 };
        var usable = picks.Rows.Where(Usable).ToList();

        // Always the best ones, whatever is selected (owner, 2026-10-31): the selected target no longer takes the last place (#101), as
        // the sidebar's Target row and its recent list already say which target the dial shows, and the swap made the list jump.
        var rows = usable.OrderBy(row => NeedsWork(row) ? 0 : 1).ThenBy(row => row.Rank).Take(count).ToList();

        var local = new LocalTime(result.Site.TimeZone);
        string Window(string id) => result.Plan.Picks.FirstOrDefault(p => p.Target.Id == id) is { Windows.Count: > 0 } pick
            ? string.Join(", ", pick.Windows.Select(w => $"{local.Clock(w.StartUtc)}–{local.Clock(w.EndUtc)}"))
            : "";

        return rows.Select(row =>
        {
            var subtitle = "No project";
            if (row.Project is { } project)
            {
                var goal = project.Rows.Sum(r => r.GoalHours);
                var done = project.Rows.Sum(r => r.Hours);
                subtitle = $"Project: {done.ToString("0.#", CultureInfo.InvariantCulture)} of {goal.ToString("0.#", CultureInfo.InvariantCulture)} h done";
            }

            return new BestPick(row.Id, $"{row.ShownId} {row.Name}".TrimEnd(), subtitle, row.Hours, row.Mode, NeedsWork(row),
                Window(row.Id), row.ScoreMeter is { Value: { } value } ? $"{value} / 10" : "", row.ScoreMeter, row.ScoreExtra);
        }).ToList();
    }
}

