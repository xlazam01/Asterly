using System.Globalization;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core;

/// <summary>A stretch of the dark with one state of the sky (#112): local start and end, a title, its level, what it means at the telescope, and its figures.</summary>
public sealed record WeatherChapter(string From, string To, string Title, SignalLevel Level, string Text, string Facts);

/// <summary>
/// One weather factor against the limit the verdict uses (#112): its worst value over the dark hours, the local hour of it, how far that
/// is from the limit, whether it is past it, and a bar on the same scale as the night's tile.
/// </summary>
public sealed record LimitMargin(string Name, string Value, string When, string Distance, bool Exceeded, TileGauge Gauge);

/// <summary>
/// One forecast hour on the meteogram, placed on the axis from sunset (0) to sunrise (1): From and To may run past the ends for the
/// hours that hold sunset and sunrise. The layers, wind direction and fog are null where the forecast does not give them. Readout is
/// what the hover line says for the hour.
/// </summary>
public sealed record MeteogramHour(
    string Label, double From, double To, bool Dark, double Cloud, double? Low, double? Mid, double? High, double RainMm, double TempC,
    double? DewC, double Humidity, double WindMs, double? GustMs, double? WindFromDeg, double? FogPercent, string Readout);

/// <summary>
/// The other forecast models against MET Norway's cloud for one hour (#237), on the night's axis: the lowest and highest total cloud
/// they give, how many put the hour in the same cloud level as MET Norway (clear, broken, overcast) out of how many gave it, the 0 to 10
/// score of that share and its level. Shown beside the forecast only; it never changes a verdict, a score or a level (COND-010).
/// </summary>
public sealed record ModelAgreement(double From, double To, double Min, double Max, int Agree, int Count, int Score, SignalLevel Level);

/// <summary>A block of the seeing forecast on the meteogram's axis, with its arcseconds and level.</summary>
public sealed record MeteogramSeeing(double From, double To, string Arcsec, SignalLevel Level);

/// <summary>A stretch of the Moon's night on the meteogram: below the horizon, behind the Site's horizon in its direction, or up.</summary>
public sealed record MeteogramMoon(double From, double To, KeogramMoonStage Stage);

/// <summary>
/// The night meteogram of Today, Weather (#112): every forecast value on one axis from sunset to sunrise, with the dark window, the
/// seeing blocks and the Moon in the keogram's stages (owner, 2026-10-31; no target here, so never "blocks"). ClearLimit is the cloud
/// the verdict still calls clear.
/// </summary>
public sealed record Meteogram(
    string StartLabel, string EndLabel, double DarkFrom, double DarkTo, IReadOnlyList<MeteogramHour> Hours,
    IReadOnlyList<MeteogramSeeing> Seeing, IReadOnlyList<MeteogramMoon> Moon, double ClearLimit)
{
    /// <summary>The other models' agreement per hour (#237); empty when they are off or did not answer.</summary>
    public IReadOnlyList<ModelAgreement> Models { get; init; } = Array.Empty<ModelAgreement>();

    /// <summary>The whole local hours from sunset to sunrise on the same axis as the week rows (#398), for the hour axis at the top and the bottom.</summary>
    public IReadOnlyList<NightStripTick> Ticks { get; init; } = Array.Empty<NightStripTick>();
}

/// <summary>
/// One bar of a week night's cloud strip (#235), on the night's axis from sunset (0) to sunrise (1), with its cloud and level. Hours
/// that hold one forecast step (MET Norway's 6-hour steps after about two days) are one bar, so held values never read as hourly detail.
/// </summary>
public sealed record NightStripBar(double From, double To, double Cloud, SignalLevel Level);

/// <summary>A whole local hour on a week night's axis, with its label ("22").</summary>
public sealed record NightStripTick(double At, string Label);

/// <summary>What a mark on a week night's risk lane stands for: the engine's own rules for rain (not clear) and its wind, gust and dew warnings.</summary>
public enum NightRisk { Rain, Wind, Gust, Dew }

/// <summary>A stretch of the dark where one risk holds, on the night's axis, with its level: red for rain (the hour is not clear), yellow for a warning.</summary>
public sealed record NightStripRisk(double From, double To, NightRisk Risk, SignalLevel Level);

/// <summary>
/// A night of the week ahead on Today, Weather (#235): its cloud bars from sunset to sunrise, the dark window, the risks in the dark,
/// the Moon in the shared stages (<see cref="WeatherNight.MoonStages"/>), the whole hours, its worst dark hour in one line, and the
/// air temperature over the dark ("air -2 to 5 °C").
/// </summary>
public sealed record NightStrip(
    double DarkFrom, double DarkTo, IReadOnlyList<NightStripBar> Bars, IReadOnlyList<MeteogramMoon> Moon, IReadOnlyList<NightStripTick> Ticks, string Worst,
    IReadOnlyList<NightStripRisk> Risks, string Air)
{
    /// <summary>The other models' agreement over the dark hours (#237); empty when they are off or do not reach the night.</summary>
    public IReadOnlyList<ModelAgreement> Models { get; init; } = Array.Empty<ModelAgreement>();

    /// <summary>"models agree 7 of 9 dark hours": the dark forecast hours where at least half the models agree with MET Norway; null without models.</summary>
    public string? ModelsText { get; init; }

    /// <summary>The forecast gives no gusts for any dark hour of this night; said once under the week ahead, not on every row (#398).</summary>
    public bool NoGusts { get; init; }
}

/// <summary>Builds the chapters, the limit margins and the meteogram of the Weather page from the plan. Thresholds are the plan's own.</summary>
public static class WeatherNight
{
    private static readonly CultureInfo Number = CultureInfo.InvariantCulture;

    /// <summary>The forecast hours that overlap the dark, each with the part of it inside the dark.</summary>
    private static List<(HourlyConditions Hour, DateTime From, DateTime To)> DarkSlices(PlanResult result) =>
        DarkSlices(result.Plan.Night, result.Forecast?.Snapshot);

    private static List<(HourlyConditions Hour, DateTime From, DateTime To)> DarkSlices(NightSummary night, ConditionsSnapshot? forecast)
    {
        var slices = new List<(HourlyConditions, DateTime, DateTime)>();
        if (night is not { DuskUtc: { } dusk, DawnUtc: { } dawn } || forecast is not { } snapshot)
            return slices;

        foreach (var hour in snapshot.Hours)
        {
            var from = hour.HourStartUtc > dusk ? hour.HourStartUtc : dusk;
            var to = hour.HourStartUtc.AddHours(1) < dawn ? hour.HourStartUtc.AddHours(1) : dawn;
            if (to > from)
                slices.Add((hour, from, to));
        }

        return slices;
    }

    /// <summary>
    /// The dark hours the limit margins judge (#399): the verdict's longest clear stretch when it has one, so a Go night never shows a
    /// red hour outside the stretch it rests on, otherwise the whole dark. Display only; the verdict is the engine's.
    /// </summary>
    private static List<(HourlyConditions Hour, DateTime From, DateTime To)> MarginSlices(PlanResult result)
    {
        var dark = DarkSlices(result);
        if (result.Plan.Conditions.Verdict is not { LongestClearStartUtc: { } from, LongestClearEndUtc: { } to })
            return dark;

        var inside = dark.Where(s => s.To > from && s.From < to).ToList();
        return inside.Count == 0 ? dark : inside;
    }

    /// <summary>The heading over the limit margins: names the stretch they judge (#399).</summary>
    public static string MarginsTitle(PlanResult result)
    {
        var local = new LocalTime(result.Site.TimeZone);
        return result.Plan.Conditions.Verdict is { LongestClearStartUtc: { } from, LongestClearEndUtc: { } to }
            && DarkSlices(result).Any(s => s.To > from && s.From < to)
            ? $"Worst hour of the clear stretch {local.Clock(from)}–{local.Clock(to)}, against the limits"
            : "Worst dark hour against the limits";
    }

    private static string Duration(TimeSpan span) =>
        span.TotalMinutes < 60 ? $"{Math.Round(span.TotalMinutes):0} min"
        : span.Minutes == 0 ? $"{span.Hours} h"
        : $"{(int)span.TotalHours} h {span.Minutes} min";

    /// <summary>
    /// The dark split into stretches of one cloud level (clear, broken, overcast), neighbouring hours of the same level joined. A clear or
    /// broken stretch shorter than the minimum window is "A short gap": no target can use it.
    /// </summary>
    public static IReadOnlyList<WeatherChapter> Chapters(PlanResult result)
    {
        var limits = result.Limits;
        var local = new LocalTime(result.Site.TimeZone);
        var slices = DarkSlices(result);
        var groups = new List<List<(HourlyConditions Hour, DateTime From, DateTime To)>>();
        foreach (var slice in slices)
        {
            if (groups.Count > 0 && Tonight.CloudLevel(groups[^1][0].Hour.CloudCoverPercent, limits) == Tonight.CloudLevel(slice.Hour.CloudCoverPercent, limits))
                groups[^1].Add(slice);
            else
                groups.Add(new() { slice });
        }

        return groups.Select(group =>
        {
            var level = Tonight.CloudLevel(group[0].Hour.CloudCoverPercent, limits);
            var length = group[^1].To - group[0].From;
            var hours = group.Select(g => g.Hour).ToList();
            var cloud = hours.Average(h => h.CloudCoverPercent);
            var shortGap = level != SignalLevel.Red && length < limits.MinimumWindow;
            var title = shortGap ? "A short gap" : level switch { SignalLevel.Green => "Clear", SignalLevel.Yellow => "Broken cloud", _ => "Overcast" };

            var text = level == SignalLevel.Red
                ? $"Cloud averaging {cloud.ToString("0", Number)} %{Layers(hours)}. Nothing to image."
                : shortGap
                    ? $"{Duration(length)}, under the {limits.MinimumWindowMinutes.ToString("0", Number)}-minute window rule: no target is usable. Worth a test frame, not a sequence."
                    : $"{Duration(length)} with cloud averaging {cloud.ToString("0", Number)} %" + (result.Forecast?.Snapshot?.IsOld == true ? ", by an old forecast." : ": long enough for a sequence.");

            var rain = group.Sum(g => g.Hour.PrecipitationMm * (g.To - g.From).TotalHours);
            if (rain >= 0.05)
                text += $" Rain {rain.ToString("0.0", Number)} mm.";
            var gaps = hours.Where(h => h.DewPointC is not null).Select(h => h.TemperatureC - h.DewPointC!.Value).ToList();
            if (gaps.Count > 0 && gaps.Min() <= limits.DewSpreadWarningC)
                text += $" The air comes within {gaps.Min().ToString("0.0", Number)} °C of the dew point: dew risk.";
            var wind = hours.Max(h => h.WindSpeedMs);
            if (wind >= limits.WindWarningMs)
                text += $" Wind up to {wind.ToString("0", Number)} m/s.";

            var facts = $"cloud up to {hours.Max(h => h.CloudCoverPercent).ToString("0", Number)} % · rain {rain.ToString("0.0", Number)} mm"
                + $" · humidity up to {hours.Max(h => h.HumidityPercent).ToString("0", Number)} % · wind up to {wind.ToString("0", Number)} m/s";
            return new WeatherChapter(local.Clock(group[0].From), local.Clock(group[^1].To), title, level, text, facts);
        }).ToList();
    }

    /// <summary>", mostly mid and high cloud": the layers that average half cover or more; nothing when the forecast gives no layers.</summary>
    private static string Layers(IReadOnlyList<HourlyConditions> hours)
    {
        if (hours.Any(h => h.CloudLowPercent is null || h.CloudMidPercent is null || h.CloudHighPercent is null))
            return "";

        var thick = new[] { ("low", hours.Average(h => h.CloudLowPercent!.Value)), ("mid", hours.Average(h => h.CloudMidPercent!.Value)), ("high", hours.Average(h => h.CloudHighPercent!.Value)) }
            .Where(l => l.Item2 >= 50).Select(l => l.Item1).ToList();
        return thick.Count == 0 ? ", spread over every layer" : $", mostly {string.Join(" and ", thick)} cloud";
    }

    /// <summary>
    /// Each weather factor's worst dark hour against the verdict's limit: cloud, rain, wind, gusts (when the forecast gives any), the gap
    /// to the dew point (when it gives one) and humidity. The bars use the scales of the night's tiles.
    /// </summary>
    public static IReadOnlyList<LimitMargin> Margins(PlanResult result)
    {
        var limits = result.Limits;
        var local = new LocalTime(result.Site.TimeZone);
        var slices = MarginSlices(result);
        var hours = slices.Select(s => s.Hour).ToList();
        if (hours.Count == 0)
            return Array.Empty<LimitMargin>();

        static double Share(double value, double full) => Math.Clamp(value / full, 0.0, 1.0);
        string When(HourlyConditions h) => local.Clock(slices.First(s => s.Hour == h).From);
        string Over(double distance, string unit, string format, string limit) =>
            $"{Math.Abs(distance).ToString(format, Number)}{unit} {(distance > 0 ? "over" : "under")} {limit}";
        var margins = new List<LimitMargin>();

        var cloudy = hours.MaxBy(h => h.CloudCoverPercent)!;
        margins.Add(new LimitMargin("Cloud", $"{cloudy.CloudCoverPercent.ToString("0", Number)} %", When(cloudy),
            Over(cloudy.CloudCoverPercent - limits.ClearCloudMaxPercent, " %", "0", $"a {limits.ClearCloudMaxPercent.ToString("0", Number)} % limit"), cloudy.CloudCoverPercent > limits.ClearCloudMaxPercent,
            new TileGauge(cloudy.CloudCoverPercent / 100.0, limits.ClearCloudMaxPercent / 100.0, Tonight.CloudLevel(cloudy.CloudCoverPercent, limits))));

        var wet = hours.MaxBy(h => h.PrecipitationMm)!;
        var rainy = wet.PrecipitationMm >= limits.RainNotClearMm;
        margins.Add(new LimitMargin("Rain", $"{wet.PrecipitationMm.ToString("0.0", Number)} mm", When(wet),
            Over(wet.PrecipitationMm - limits.RainNotClearMm, " mm", "0.0", $"a {limits.RainNotClearMm.ToString("0.0", Number)} mm limit"), rainy,
            new TileGauge(Share(wet.PrecipitationMm, 10 * limits.RainNotClearMm), 0.1, rainy ? SignalLevel.Red : SignalLevel.Green)));

        var windy = hours.MaxBy(h => h.WindSpeedMs)!;
        var strong = windy.WindSpeedMs >= limits.WindWarningMs;
        margins.Add(new LimitMargin("Wind", $"{windy.WindSpeedMs.ToString("0", Number)} m/s", When(windy),
            Over(windy.WindSpeedMs - limits.WindWarningMs, " m/s", "0", $"a {limits.WindWarningMs.ToString("0", Number)} m/s warning"), strong,
            new TileGauge(Share(windy.WindSpeedMs, 2 * limits.WindWarningMs), 0.5, strong ? SignalLevel.Yellow : SignalLevel.Green)));

        if (hours.Where(h => h.GustMs is not null).MaxBy(h => h.GustMs) is { GustMs: { } gust } gusty)
        {
            var hard = gust >= limits.GustWarningMs;
            margins.Add(new LimitMargin("Gusts", $"{gust.ToString("0", Number)} m/s", When(gusty),
                Over(gust - limits.GustWarningMs, " m/s", "0", $"a {limits.GustWarningMs.ToString("0", Number)} m/s warning"), hard,
                new TileGauge(Share(gust, 2 * limits.GustWarningMs), 0.5, hard ? SignalLevel.Yellow : SignalLevel.Green)));
        }

        if (hours.Where(h => h.DewPointC is not null).MinBy(h => h.TemperatureC - h.DewPointC!.Value) is { } dewy)
        {
            var gap = dewy.TemperatureC - dewy.DewPointC!.Value;
            var risk = gap <= limits.DewSpreadWarningC;
            var distance = Math.Abs(gap - limits.DewSpreadWarningC).ToString("0.0", Number);
            margins.Add(new LimitMargin("Dew margin", $"{gap.ToString("0.0", Number)} °C", When(dewy),
                risk ? $"{distance} °C inside a {limits.DewSpreadWarningC.ToString("0.0", Number)} °C dew limit" : $"{distance} °C above a {limits.DewSpreadWarningC.ToString("0.0", Number)} °C dew limit", risk,
                new TileGauge(Share(gap, 4 * limits.DewSpreadWarningC), 0.25, risk ? SignalLevel.Yellow : SignalLevel.Green)));
        }

        var damp = hours.MaxBy(h => h.HumidityPercent)!;
        var wetAir = damp.HumidityPercent >= limits.DewHumidityPercent;
        margins.Add(new LimitMargin("Humidity", $"{damp.HumidityPercent.ToString("0", Number)} %", When(damp),
            Over(damp.HumidityPercent - limits.DewHumidityPercent, " %", "0", $"a {limits.DewHumidityPercent.ToString("0", Number)} % dew limit"), wetAir,
            new TileGauge(damp.HumidityPercent / 100.0, limits.DewHumidityPercent / 100.0, wetAir ? SignalLevel.Yellow : SignalLevel.Green)));
        return margins;
    }

    /// <summary>
    /// The other models against MET Norway's cloud for each forecast hour from <paramref name="from"/> to <paramref name="to"/> (#237),
    /// the hour clipped to that span and placed by <paramref name="at"/>. A model agrees when its total cloud falls in the same level as
    /// MET Norway's (<see cref="Tonight.CloudLevel"/>, the plan's limits). An hour no model reaches is left out.
    /// </summary>
    public static IReadOnlyList<ModelAgreement> Agreement(
        ConditionsSnapshot? forecast, ModelsSnapshot? models, Thresholds limits, DateTime from, DateTime to, Func<DateTime, double> at)
    {
        var result = new List<ModelAgreement>();
        if (forecast is null || models is null)
            return result;

        var byHour = models.Models.Select(m => m.Hours.ToDictionary(h => h.HourStartUtc)).ToList();
        foreach (var hour in forecast.Hours.Where(h => h.HourStartUtc.AddHours(1) > from && h.HourStartUtc < to).OrderBy(h => h.HourStartUtc))
        {
            var clouds = byHour.Select(m => m.TryGetValue(hour.HourStartUtc, out var h) ? h.Total : (double?)null).Where(c => c is not null).Select(c => c!.Value).ToList();
            if (clouds.Count == 0)
                continue;

            var level = Tonight.CloudLevel(hour.CloudCoverPercent, limits);
            var agree = clouds.Count(c => Tonight.CloudLevel(c, limits) == level);
            var score = Favourability.Agreement(agree, clouds.Count);
            var start = hour.HourStartUtc > from ? hour.HourStartUtc : from;
            var end = hour.HourStartUtc.AddHours(1) < to ? hour.HourStartUtc.AddHours(1) : to;
            result.Add(new ModelAgreement(at(start), at(end), clouds.Min(), clouds.Max(), agree, clouds.Count, score, Favourability.Level(score)));
        }

        return result;
    }

    /// <summary>" · models 20-85 %, 3 of 4 agree": the hover words for an hour's agreement.</summary>
    private static string AgreementWords(ModelAgreement a) =>
        $" · models {a.Min.ToString("0", Number)}–{a.Max.ToString("0", Number)} %, {a.Agree} of {a.Count} agree";

    private static readonly string[] Points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    /// <summary>The compass point a wind comes from: 187 degrees is S.</summary>
    public static string Compass(double fromDeg) => Points[(int)Math.Round(((fromDeg % 360) + 360) % 360 / 45.0) % 8];

    /// <summary>
    /// The Moon through the night on the axis from sunset (0) to sunrise (1), in the keogram's stages without a target: below the
    /// horizon, up but behind the Site's horizon in its direction, or up. Weather's meteogram and Sky and Moon's strip share it, so the
    /// two pages never tell the Moon differently. Empty without a twilight or a Moon track.
    /// </summary>
    public static IReadOnlyList<MeteogramMoon> MoonStages(NightSummary night)
    {
        var moon = new List<MeteogramMoon>();
        if (night is not { Twilight: { } t, MoonTrack: { } track })
            return moon;

        var axis = (t.SunriseUtc - t.SunsetUtc).TotalHours;
        double At(DateTime utc) => (utc - t.SunsetUtc).TotalHours / axis;
        for (var i = 0; i + 1 < track.TimesUtc.Count; i++)
        {
            if (track.TimesUtc[i + 1] <= t.SunsetUtc || track.TimesUtc[i] >= t.SunriseUtc)
                continue;
            var altitude = (track.AltitudeDeg[i] + track.AltitudeDeg[i + 1]) / 2;
            var horizon = track.HorizonDeg is { } h ? (h[i] + h[i + 1]) / 2 : 0.0;
            var stage = altitude <= 0 ? KeogramMoonStage.Below : altitude <= horizon ? KeogramMoonStage.Hidden : KeogramMoonStage.Up;
            var (from, to) = (Math.Max(0, At(track.TimesUtc[i])), Math.Min(1, At(track.TimesUtc[i + 1])));
            if (moon.Count > 0 && moon[^1].Stage == stage)
                moon[^1] = moon[^1] with { To = to };
            else
                moon.Add(new MeteogramMoon(from, to, stage));
        }

        return moon;
    }

    /// <summary>The hours from sunset to sunrise on one axis, with the dark window, the seeing and the Moon; null without a forecast for the night.</summary>
    public static Meteogram? Meteogram(PlanResult result)
    {
        var night = result.Plan.Night;
        if (night is not { Twilight: { } t, DuskUtc: { } dusk, DawnUtc: { } dawn } || result.Forecast?.Snapshot is not { } snapshot)
            return null;

        var local = new LocalTime(result.Site.TimeZone);
        var axis = (t.SunriseUtc - t.SunsetUtc).TotalHours;
        double At(DateTime utc) => (utc - t.SunsetUtc).TotalHours / axis;

        var agreement = Agreement(snapshot, result.Models?.Snapshot, result.Limits, t.SunsetUtc, t.SunriseUtc, At);
        var hours = snapshot.Hours.Where(h => h.HourStartUtc.AddHours(1) > t.SunsetUtc && h.HourStartUtc < t.SunriseUtc).Select(h =>
        {
            var models = agreement.FirstOrDefault(a => Math.Abs(a.From - Math.Max(0, At(h.HourStartUtc))) < 1e-9);
            var readout = $"{local.Clock(h.HourStartUtc)} · cloud {h.CloudCoverPercent.ToString("0", Number)} %"
                + (h is { CloudLowPercent: { } lo, CloudMidPercent: { } mi, CloudHighPercent: { } hi }
                    ? $" (low {lo.ToString("0", Number)}, mid {mi.ToString("0", Number)}, high {hi.ToString("0", Number)})" : "")
                + $" · air {h.TemperatureC.ToString("0.0", Number)} °C"
                + (h.DewPointC is { } d ? $", dew point {d.ToString("0.0", Number)} °C" : "")
                + $" · humidity {h.HumidityPercent.ToString("0", Number)} %"
                + $" · wind {h.WindSpeedMs.ToString("0", Number)} m/s"
                + (h.GustMs is { } g ? $", gusts {g.ToString("0", Number)}" : "")
                + (h.WindFromDeg is { } from ? $" from {Compass(from)}" : "")
                + $" · rain {h.PrecipitationMm.ToString("0.0", Number)} mm"
                + (h.FogPercent is { } fog and > 0 ? $" · fog {fog.ToString("0", Number)} %" : "")
                + (models is null ? "" : AgreementWords(models));
            return new MeteogramHour(
                new LocalTime(result.Site.TimeZone).HourLabel(h.HourStartUtc),
                At(h.HourStartUtc), At(h.HourStartUtc.AddHours(1)), h.HourStartUtc.AddHours(1) > dusk && h.HourStartUtc < dawn,
                h.CloudCoverPercent, h.CloudLowPercent, h.CloudMidPercent, h.CloudHighPercent, h.PrecipitationMm, h.TemperatureC, h.DewPointC,
                h.HumidityPercent, h.WindSpeedMs, h.GustMs, h.WindFromDeg, h.FogPercent, readout);
        }).ToList();

        var seeing = (result.Seeing?.Snapshot?.Points ?? Array.Empty<SeeingPoint>())
            .Where(p => p.EndUtc > t.SunsetUtc && p.StartUtc < t.SunriseUtc)
            .Select(p => new MeteogramSeeing(Math.Max(0, At(p.StartUtc)), Math.Min(1, At(p.EndUtc)), SevenTimerScale.Arcsec(p.Seeing),
                Favourability.Level(Favourability.Seeing(p.Seeing))))
            .ToList();

        var moon = MoonStages(night);

        var ticks = local.WholeHours(t.SunsetUtc, t.SunriseUtc).Select(w => new NightStripTick(At(w.Utc), w.Hour.ToString("00", Number))).ToList();
        return new Meteogram(local.Clock(t.SunsetUtc), local.Clock(t.SunriseUtc), At(dusk), At(dawn), hours, seeing, moon, result.Limits.ClearCloudMaxPercent)
        {
            Models = agreement,
            Ticks = ticks,
        };
    }

    /// <summary>
    /// A week night's cloud strip (#235): the forecast from sunset to sunrise as bars, neighbouring hours with the same values joined
    /// into one (a held 6-hour step), the risk stretches, the air temperature range, and the worst dark hour as cloud, rain, wind and
    /// the dew margin. Null without a twilight, a dark window or forecast hours in the night.
    /// </summary>
    public static NightStrip? Strip(NightSummary night, ConditionsSnapshot? forecast, Thresholds limits, string timeZone, ModelsSnapshot? models = null)
    {
        if (night is not { Twilight: { } t, DuskUtc: { } dusk, DawnUtc: { } dawn } || forecast is null)
            return null;

        var axis = (t.SunriseUtc - t.SunsetUtc).TotalHours;
        double At(DateTime utc) => (utc - t.SunsetUtc).TotalHours / axis;
        var hours = forecast.Hours.Where(h => h.HourStartUtc.AddHours(1) > t.SunsetUtc && h.HourStartUtc < t.SunriseUtc).OrderBy(h => h.HourStartUtc).ToList();
        var slices = DarkSlices(night, forecast);
        if (hours.Count == 0 || slices.Count == 0)
            return null;

        var bars = new List<(HourlyConditions Hour, DateTime From, DateTime To)>();
        foreach (var h in hours)
        {
            if (bars.Count > 0 && bars[^1].To == h.HourStartUtc && bars[^1].Hour with { HourStartUtc = default } == h with { HourStartUtc = default })
                bars[^1] = bars[^1] with { To = h.HourStartUtc.AddHours(1) };
            else
                bars.Add((h, h.HourStartUtc, h.HourStartUtc.AddHours(1)));
        }

        var local = new LocalTime(timeZone);
        var ticks = local.WholeHours(t.SunsetUtc, t.SunriseUtc).Select(w => new NightStripTick(At(w.Utc), w.Hour.ToString("00", Number))).ToList();

        var dark = slices.Select(s => s.Hour).ToList();
        var rain = slices.Sum(s => s.Hour.PrecipitationMm * (s.To - s.From).TotalHours);
        // A no-break space between each number and its unit, so a narrow row never wraps a unit onto a line of its own.
        var worst = $"cloud up to {dark.Max(h => h.CloudCoverPercent).ToString("0", Number)} % · rain {rain.ToString("0.0", Number)} mm"
            + $" · wind up to {dark.Max(h => h.WindSpeedMs).ToString("0", Number)} m/s";
        var gaps = dark.Where(h => h.DewPointC is not null).Select(h => h.TemperatureC - h.DewPointC!.Value).ToList();
        if (gaps.Count > 0)
            worst += $" · dew margin {gaps.Min().ToString("0.0", Number)} °C";
        // MET Norway gives no gusts for some places and fewer values in its later steps: the week ahead says so once, not "calm" (NoGusts).
        var air = $"air {dark.Min(h => h.TemperatureC).ToString("0", Number)} to {dark.Max(h => h.TemperatureC).ToString("0", Number)} °C";

        // The risks by the rules of the engine's verdict and warnings (ConditionsAssessment), each dark slice once per risk, and
        // neighbouring slices of one risk joined. The dew rule falls back to humidity where the forecast gives no dew point, as the engine's does.
        var risks = new List<NightStripRisk>();
        foreach (var (risk, holds) in new (NightRisk, Func<HourlyConditions, bool>)[]
        {
            (NightRisk.Rain, h => h.PrecipitationMm >= limits.RainNotClearMm),
            (NightRisk.Wind, h => h.WindSpeedMs >= limits.WindWarningMs),
            (NightRisk.Gust, h => h.GustMs >= limits.GustWarningMs),
            (NightRisk.Dew, h => h.DewPointC is { } d ? h.TemperatureC - d <= limits.DewSpreadWarningC : h.HumidityPercent >= limits.DewHumidityPercent),
        })
        {
            var level = risk == NightRisk.Rain ? SignalLevel.Red : SignalLevel.Yellow;
            foreach (var slice in slices.Where(s => holds(s.Hour)))
            {
                var (from, to) = (At(slice.From), At(slice.To));
                if (risks.Count > 0 && risks[^1].Risk == risk && Math.Abs(risks[^1].To - from) < 1e-9)
                    risks[^1] = risks[^1] with { To = to };
                else
                    risks.Add(new NightStripRisk(from, to, risk, level));
            }
        }

        // The other models over the dark hours only, where the verdict is made (#237).
        var agreement = Agreement(forecast, models, limits, dusk, dawn, At);
        var agreed = agreement.Count(a => a.Level != SignalLevel.Red);
        return new NightStrip(At(dusk), At(dawn),
            bars.Select(b => new NightStripBar(At(b.From), At(b.To), b.Hour.CloudCoverPercent, Tonight.CloudLevel(b.Hour.CloudCoverPercent, limits))).ToList(),
            MoonStages(night), ticks, worst, risks, air)
        {
            Models = agreement,
            NoGusts = dark.All(h => h.GustMs is null),
            ModelsText = agreement.Count == 0 ? null : $"models agree {agreed} of {agreement.Count} dark hours",
        };
    }
}
