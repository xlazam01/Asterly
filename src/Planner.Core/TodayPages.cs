using System.Globalization;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core;

/// <summary>One value of a forecast hour: the number as shown and its bar against the verdict's limit; no bar when the forecast lacks it.</summary>
public sealed record WeatherCell(string Value, TileGauge? Gauge);

/// <summary>One forecast hour of Today, Weather (#109), from sunset to sunrise: its local hour, whether it is in the dark, and each value.</summary>
public sealed record WeatherHour(string Label, bool Dark, WeatherCell Cloud, WeatherCell Rain, WeatherCell Wind, WeatherCell Dew, WeatherCell Humidity);

/// <summary>One 3-hour block of the seeing forecast: its local hours, the arcseconds, and a bar with the same score as the Seeing signal.</summary>
public sealed record SeeingBlock(string Label, string Arcsec, TileGauge Gauge);

/// <summary>
/// Today, Weather: the forecast hour by hour, the seeing blocks, and where both come from and how old they are. The gauges use the
/// scales and limits of the night's tiles (<see cref="Tonight.Tiles"/>), so a bar here and the tile on the home page never disagree.
/// The page (#112) puts the night's chapters on top, the meteogram in the middle and the limit margins at the foot.
/// </summary>
public sealed record WeatherPage(
    IReadOnlyList<WeatherHour> Hours,
    IReadOnlyList<SeeingBlock> Seeing,
    IReadOnlyList<string> Sources,
    string? Empty,
    IReadOnlyList<WeatherChapter> Chapters,
    IReadOnlyList<LimitMargin> Margins,
    Meteogram? Meteogram)
{
    /// <summary>The heading over the limit margins; names the clear stretch they judge (#399).</summary>
    public string MarginsTitle { get; init; } = "Worst dark hour against the limits";

    /// <summary>Said above the hours when they are an old forecast's, which rates nothing (#485); null otherwise.</summary>
    public string? OldForecast { get; init; }

    public static WeatherPage From(PlanResult result)
    {
        var night = result.Plan.Night;
        var limits = result.Limits;
        var number = CultureInfo.InvariantCulture;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(result.Site.TimeZone);
        string Hour(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, zone).ToString("HH", number);
        static double Share(double value, double full) => Math.Clamp(value / full, 0.0, 1.0);

        var hours = new List<WeatherHour>();
        if (night.Twilight is { } twilight && result.Forecast?.Snapshot is { } snapshot)
            foreach (var h in snapshot.Hours.Where(h => h.HourStartUtc.AddHours(1) > twilight.SunsetUtc && h.HourStartUtc < twilight.SunriseUtc))
            {
                var calm = h.WindSpeedMs < limits.WindWarningMs && (h.GustMs is null || h.GustMs < limits.GustWarningMs);
                var gap = h.DewPointC is { } dewPoint ? h.TemperatureC - dewPoint : (double?)null;
                hours.Add(new WeatherHour(
                    Hour(h.HourStartUtc),
                    night is { DuskUtc: { } dusk, DawnUtc: { } dawn } && h.HourStartUtc.AddHours(1) > dusk && h.HourStartUtc < dawn,
                    new WeatherCell(h.CloudCoverPercent.ToString("0", number),
                        new TileGauge(h.CloudCoverPercent / 100.0, limits.ClearCloudMaxPercent / 100.0, Tonight.CloudLevel(h.CloudCoverPercent, limits))),
                    new WeatherCell(h.PrecipitationMm.ToString("0.0", number),
                        new TileGauge(Share(h.PrecipitationMm, 10 * limits.RainNotClearMm), 0.1, h.PrecipitationMm < limits.RainNotClearMm ? SignalLevel.Green : SignalLevel.Red)),
                    new WeatherCell(h.GustMs is { } g ? $"{h.WindSpeedMs.ToString("0", number)} / {g.ToString("0", number)}" : h.WindSpeedMs.ToString("0", number),
                        new TileGauge(Share(h.WindSpeedMs, 2 * limits.WindWarningMs), 0.5, calm ? SignalLevel.Green : SignalLevel.Yellow)),
                    gap is { } margin
                        ? new WeatherCell(margin.ToString("0.0", number),
                            new TileGauge(Share(margin, 4 * limits.DewSpreadWarningC), 0.25, margin > limits.DewSpreadWarningC ? SignalLevel.Green : SignalLevel.Yellow))
                        : new WeatherCell("-", null),
                    new WeatherCell(h.HumidityPercent.ToString("0", number),
                        new TileGauge(h.HumidityPercent / 100.0, limits.DewHumidityPercent / 100.0, h.HumidityPercent < limits.DewHumidityPercent ? SignalLevel.Green : SignalLevel.Yellow))));
            }

        var seeing = new List<SeeingBlock>();
        if (night.Twilight is { } axis && result.Seeing?.Snapshot is { } blocks)
            foreach (var block in blocks.Points.Where(p => p.EndUtc > axis.SunsetUtc && p.StartUtc < axis.SunriseUtc))
            {
                var score = Favourability.Seeing(block.Seeing);
                seeing.Add(new SeeingBlock($"{Hour(block.StartUtc)}–{Hour(block.EndUtc)}", SevenTimerScale.Arcsec(block.Seeing),
                    new TileGauge(score / 10.0, null, Favourability.Level(score))));
            }

        string Age(DateTime issuedUtc)
        {
            var age = result.Now.UtcDateTime - issuedUtc;
            var minutes = (int)Math.Max(0, Math.Round(age.TotalMinutes));
            var text = minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
            return $"issued {new LocalTime(result.Site.TimeZone).Issued(issuedUtc, result.Now)}, {text} old";
        }

        string Source(string name, bool asked, DateTime? issuedUtc, string? problem, bool got, bool old = false) =>
            !asked ? $"{name}: off"
            : !got ? $"{name}: not available" + (problem is null ? "" : $" ({problem})")
            : issuedUtc is { } issued ? $"{name}: {(old ? "too old to rate a night" : "in use")}, {Age(issued)}"
            : $"{name}: in use";

        var sources = new[]
        {
            Source("MET Norway", result.Forecast is not null, result.Forecast?.Snapshot?.IssuedAtUtc, result.Forecast?.Problem, result.Forecast?.Snapshot is not null,
                result.Forecast?.Snapshot?.IsOld == true),
            Source("7Timer seeing", result.Seeing is not null, result.Seeing?.Snapshot?.IssuedUtc, result.Seeing?.Problem, result.Seeing?.Snapshot is not null),
            ModelsSource(result),
        };

        // #237: the other models, for agreement only. Their answer has no issue time, so the fetch time is said instead.
        string ModelsSource(PlanResult r) =>
            r.Models is not { } m ? "Other models (Open-Meteo): off"
            : m.Snapshot is not { } s ? "Other models (Open-Meteo): not available" + (m.Problem is null ? "" : $" ({m.Problem})")
            : $"Other models (Open-Meteo): {string.Join(", ", s.Models.Select(x => x.Model.Name))}, fetched "
              + new LocalTime(r.Site.TimeZone).Issued(s.FetchedUtc, r.Now)
              + (m.Kept ? $", kept ({m.Problem})" : "") + "; agreement only, never the verdict";

        var empty = hours.Count > 0 ? null
            : result.Forecast is null ? "No forecast for this night. Turn on MET Norway in Settings, Basic."
            : result.Forecast.Snapshot is null ? $"No forecast for this night: {result.Forecast.Problem ?? "MET Norway did not answer"}."
            : "The forecast does not reach this night.";
        return new WeatherPage(hours, seeing, sources, empty, WeatherNight.Chapters(result), WeatherNight.Margins(result), WeatherNight.Meteogram(result))
        {
            MarginsTitle = WeatherNight.MarginsTitle(result),
            OldForecast = result.Plan.Conditions.ForecastOld ? Core.OldForecast.Sentence(result) : null,
        };
    }
}

/// <summary>A stage of the night on Today, Sky and Moon: its name, local start and end, its place on the axis (0 sunset to 1 sunrise), and how dark the sky is then (0 day to 1 the dark window).</summary>
public sealed record SkyPhase(string Name, string From, string To, double Start, double End, double Darkness);

/// <summary>A stretch of the axis (0 sunset to 1 sunrise), such as when the Moon is up.</summary>
public sealed record AxisSpan(double From, double To);

/// <summary>
/// Today, Sky and Moon (#109): the twilight stages and the dark window on one axis from sunset to sunrise, the Moon's phase, rise, set and
/// its stages through the night (as on Weather and the keogram), and how close it comes to the selected target. Steps of ink carry the stages, the dark window
/// the most, so the strip reads the same in both themes and in night mode, where there is no hue (ADR 0005).
/// </summary>
public sealed record SkyPage(
    IReadOnlyList<SkyPhase> Phases,
    string StartLabel,
    string EndLabel,
    string DarkText,
    string MoonText,
    TileGauge MoonGauge,
    string MoonRiseSet,
    IReadOnlyList<MeteogramMoon> Moon,
    string? Separation,
    TileGauge? SeparationGauge)
{
    /// <summary>The broadband Moon limit named beside the distance bar, where its tick is ("60° limit"); null without a target.</summary>
    public string? SeparationLimit { get; init; }

    /// <summary>The target and its closest approach, "NGC0224 59°", written at the start of the distance bar (#388).</summary>
    public string? SeparationLabel { get; init; }

    /// <summary>The values written on the age and distance bars (#388): "Day 11.3 of 29.6" and "389 900 km, 0.51°".</summary>
    public string AgeLabel { get; init; } = "";

    public string DistanceLabel { get; init; } = "";

    /// <summary>The lit fraction of the Moon's disc (0 to 1), for its picture.</summary>
    public double MoonFraction { get; init; }

    /// <summary>Whether the Moon is waning (lit on the left, seen from the north), from its phase name.</summary>
    public bool MoonWaning { get; init; }

    /// <summary>The dark time the Moon cannot spoil (#201), marked under the Sky lane, and the same in words.</summary>
    public IReadOnlyList<AxisSpan> MoonFree { get; init; } = Array.Empty<AxisSpan>();

    public string MoonFreeText { get; init; } = "";

    /// <summary>Where the Moon rises and sets on the horizon and when it clears it (#204); empty when nothing is known.</summary>
    public string MoonHorizon { get; init; } = "";

    /// <summary>Tonight's paths of the Moon and the selected target over the horizon (#203).</summary>
    public SkyMap? Map { get; init; }

    /// <summary>The Moon's age in its month (#205), with a bar from one new Moon to the next.</summary>
    public string AgeText { get; init; } = "";

    public TileGauge? AgeGauge { get; init; }

    public IReadOnlyList<MoonPhaseItem> NextPhases { get; init; } = Array.Empty<MoonPhaseItem>();

    /// <summary>The Moon's distance and apparent size (#206), with a bar from its farthest (empty) to its nearest (full).</summary>
    public string DistanceText { get; init; } = "";

    public TileGauge? DistanceGauge { get; init; }

    public string ApsisText { get; init; } = "";

    /// <summary>
    /// The Moon's frame the large picture is drawn for (#207, #208): its libration and sub-solar point seen from the Site when the
    /// Moon is highest between dusk and dawn (local midnight when it is not up); the picture's lit fraction is taken there too.
    /// </summary>
    public MoonView? MoonView { get; init; }

    /// <summary>The craters and ranges on the shadow line at that instant, nearest first, at most six (#208).</summary>
    public IReadOnlyList<TerminatorFeature> Terminator { get; init; } = Array.Empty<TerminatorFeature>();

    /// <summary>"Drawn for 23:40, the Moon highest; libration 5.1° east, 3.2° south" (#207).</summary>
    public string LibrationText { get; init; } = "";

    /// <summary>Moonlight through the dark toward the picked target or the zenith (#209); null without a dark window.</summary>
    public MoonlightCurve? Moonlight { get; init; }

    /// <summary>The large picture's name for a screen reader: the lit share and the features named on it.</summary>
    public string MoonPictureName => Terminator.Count == 0 ? MoonText
        : $"{MoonText}; on the terminator: {string.Join(", ", Terminator.Select(f => f.Feature.Name))}";

    public static SkyPage From(PlanResult result, PickRow? picked)
    {
        var night = result.Plan.Night;
        var number = CultureInfo.InvariantCulture;
        var local = new LocalTime(result.Site.TimeZone);
        var moon = night.Moon;

        var phases = new List<SkyPhase>();
        string start = "", end = "", dark;
        if (night is { Twilight: { } t, DuskUtc: { } dusk, DawnUtc: { } dawn })
        {
            var axisHours = (t.SunriseUtc - t.SunsetUtc).TotalHours;
            double At(DateTime utc) => Math.Clamp((utc - t.SunsetUtc).TotalHours / axisHours, 0.0, 1.0);
            void Add(string name, DateTime from, DateTime to, double darkness) =>
                phases.Add(new SkyPhase(name, local.Clock(from), local.Clock(to), At(from), At(to), darkness));

            Add("Civil dusk", t.SunsetUtc, t.CivilDuskUtc, 0.2);
            Add("Nautical dusk", t.CivilDuskUtc, t.NauticalDuskUtc, 0.4);
            // The night is planned in the nautical dark; broadband uses only the astronomical dark inside it (#243).
            if (night is { AstronomicalDuskUtc: { } astroDusk, AstronomicalDawnUtc: { } astroDawn })
            {
                Add("Astronomical dusk", dusk, astroDusk, 0.65);
                Add("Dark", astroDusk, astroDawn, 1.0);
                Add("Astronomical dawn", astroDawn, dawn, 0.65);
            }
            else
                Add("Astronomical twilight", dusk, dawn, 0.65);
            Add("Nautical dawn", t.NauticalDawnUtc, t.CivilDawnUtc, 0.4);
            Add("Civil dawn", t.CivilDawnUtc, t.SunriseUtc, 0.2);
            (start, end) = (local.Clock(t.SunsetUtc), local.Clock(t.SunriseUtc));
            var broadband = night.NarrowbandOnly
                ? "narrowband only"
                : $"broadband {(night.AstronomicalDawnUtc!.Value - night.AstronomicalDuskUtc!.Value).TotalHours.ToString("0.0", number)} h";
            dark = $"{(dawn - dusk).TotalHours.ToString("0.0", number)} h dark, {local.Clock(dusk)}–{local.Clock(dawn)}, {broadband}"
                + (local.ClockChange(dusk, dawn) is { } change ? $". {change}" : "");
        }
        else
        {
            dark = "No dark: the Sun stays above -12°.";
        }

        var riseSet = moon.RiseUtc.Select(r => "rises " + local.Clock(r)).Concat(moon.SetUtc.Select(s => "sets " + local.Clock(s))).ToList();

        string? separation = null, separationLabel = null;
        // The Night's Moon avoidance angle (#250), the limit the engine blocked broadband with.
        var avoidance = moon.AvoidanceDeg ?? result.Limits.MoonAvoidanceAtFullDeg;
        TileGauge? separationGauge = null;
        // The same distance and signal as the chip on Pick and on Today's cards (#113): the closest approach while the Moon could block.
        if (picked is not null && result.Plan.Picks.FirstOrDefault(p => p.Target.Id == picked.Id) is { } pick && MoonDistance.For(pick, result.Limits, avoidance) is { } distance)
        {
            var closest = pick.Sky!.ClosestBlockingMoonDeg ?? pick.Sky.ClosestMoonDeg!.Value;
            separation = $"{picked.ShownId}: {char.ToLowerInvariant(distance.Detail[0])}{distance.Detail[1..]}";
            separationGauge = new TileGauge(closest / 180.0, avoidance / 180.0, distance.Level);
            separationLabel = $"{picked.ShownId} {closest.ToString("0", number)}°";
        }

        var free = SkyMoon.MoonFree(result);
        var freeSpans = night.Twilight is { } axis
            ? free.Select(f => new AxisSpan(
                (f.From - axis.SunsetUtc).TotalHours / (axis.SunriseUtc - axis.SunsetUtc).TotalHours,
                (f.To - axis.SunsetUtc).TotalHours / (axis.SunriseUtc - axis.SunsetUtc).TotalHours)).ToList()
            : new List<AxisSpan>();
        // The month's facts at the night's local midnight, where the lit fraction is taken too.
        var midnight = night.Night.SearchStartUtc.AddHours(12);
        var facts = MoonMonth.At(midnight);
        // The large picture's instant (#207, #208): the Moon highest in the dark, else local midnight.
        var instant = night is { DuskUtc: { } from, DawnUtc: { } to } ? MoonFrame.InstantFor(result.Site, from, to, midnight) : midnight;
        var view = MoonFrame.At(result.Site, instant);

        return new SkyPage(
            phases, start, end, dark,
            $"{moon.IlluminationPercent.ToString("0", number)} % lit, {moon.PhaseName.ToLowerInvariant()}",
            new TileGauge(moon.IlluminationPercent / 100.0, null, null),
            riseSet.Count == 0 ? "neither rises nor sets in this night" : string.Join(", ", riseSet),
            WeatherNight.MoonStages(night), separation, separationGauge)
        {
            SeparationLimit = separation is null ? null : $"{avoidance.ToString("0", number)}° limit tonight",
            SeparationLabel = separationLabel,
            MoonFraction = Math.Clamp(view.LitFraction, 0, 1),
            MoonWaning = view.Waning,
            MoonView = view,
            Terminator = MoonFrame.OnTerminator(view),
            LibrationText = SkyMoon.LibrationText(view, instant == midnight, local.Clock(instant)),
            MoonFree = freeSpans,
            MoonFreeText = SkyMoon.MoonFreeText(result, free),
            MoonHorizon = SkyMoon.MoonHorizon(result).Text,
            Map = SkyMoon.Map(result, picked),
            Moonlight = SkyMoon.Moonlight(result, picked),
            AgeText = SkyMoon.AgeText(facts),
            AgeLabel = SkyMoon.AgeLabel(facts),
            DistanceLabel = SkyMoon.DistanceLabel(facts),
            AgeGauge = new TileGauge(Math.Clamp(facts.AgeDays / facts.LunationDays, 0, 1), 0.5, null),
            NextPhases = SkyMoon.NextPhases(result, facts),
            DistanceText = SkyMoon.DistanceText(facts),
            DistanceGauge = SkyMoon.DistanceGauge(facts),
            ApsisText = SkyMoon.ApsisText(result, facts),
        };
    }
}
