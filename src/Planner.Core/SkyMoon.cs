using System.Globalization;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One of the next four phases on Sky and Moon (#205): its name, local date and time, and how its picture is lit.</summary>
public sealed record MoonPhaseItem(string Name, string When, double Fraction, bool Waning);

/// <summary>A point on the sky map with its words: an hour on a path, the Moon's rise or set, or where it clears the horizon.</summary>
public sealed record SkyMapMark(double X, double Y, string Label);

/// <summary>
/// Tonight's sky from sunset to sunrise in the sky's own frame (#203, #204): azimuth across (0 to 1 is north through east, south and
/// west back to north) and altitude up (0 to 1 is 0° to 90°). The Site's horizon file when one applies (without one nothing hides
/// the sky, and the flat minimum targets must reach is a line: it hides nothing, the Moon least of all), the Moon's path and the
/// selected target's, each split where it wraps past north or goes under 0°, with the whole hours marked. Where they come closest
/// is joined by a line and named; the Moon's rise and set and where it clears the horizon are marked on it.
/// </summary>
public sealed record SkyMap(
    IReadOnlyList<ChartPoint> Horizon,
    IReadOnlyList<IReadOnlyList<ChartPoint>> MoonPath,
    IReadOnlyList<SkyMapMark> MoonHours,
    IReadOnlyList<IReadOnlyList<ChartPoint>> TargetPath,
    IReadOnlyList<SkyMapMark> TargetHours,
    string? TargetName,
    SkyMapMark? ClosestMoon,
    SkyMapMark? ClosestTarget,
    IReadOnlyList<SkyMapMark> MoonEvents,
    double? Minimum,
    IReadOnlyList<ChartPoint>? Limit = null);

/// <summary>
/// Moonlight through the dark on Sky and Moon (#209): how much brighter than the baseline the Moon makes the sky, as lines (one per
/// stretch with the sky point over the horizon) on the strip's axis from sunset (0) to sunrise (1) and up from the baseline (0) to
/// the scale (1). The level ticks are the sky's mag/arcsec² when the Site has a sky darkness, else magnitudes brighter than a dark
/// sky; the baseline is named; the brightest moment is said in words.
/// </summary>
public sealed record MoonlightCurve(
    string Title,
    string Brightest,
    IReadOnlyList<IReadOnlyList<ChartPoint>> Segments,
    IReadOnlyList<AxisTick> Levels,
    string BaselineLabel,
    bool FromSite,
    double DarkFrom,
    double DarkTo,
    IReadOnlyList<AxisTick> Hours);

/// <summary>
/// The Moon's month and its place in tonight's sky on Sky and Moon (#201, #203 to #206). Every value comes from the engine (the
/// Moon's track, the phases, the distance and the apsides, checked against Astropy); this only says it and lays it on the axes.
/// </summary>
public static class SkyMoon
{
    private static readonly CultureInfo Number = CultureInfo.InvariantCulture;

    private static readonly string[] Compass =
    {
        "north", "north-north-east", "north-east", "east-north-east", "east", "east-south-east", "south-east", "south-south-east",
        "south", "south-south-west", "south-west", "west-south-west", "west", "west-north-west", "north-west", "north-north-west",
    };

    /// <summary>The smallest and largest distances the Moon reaches (km), the ends of the distance bar.</summary>
    public const double ClosestKm = 356_400, FarthestKm = 406_700;

    public static string CompassName(double azimuthDeg) => Compass[(int)Math.Round(((azimuthDeg % 360) + 360) % 360 / 22.5) % 16];

    /// <summary>The Moon's altitude, azimuth and the Site's horizon in its direction at an instant, read off a straight line between track samples.</summary>
    public static (double Altitude, double Azimuth, double Horizon)? MoonAt(MoonTrack track, DateTime utc)
    {
        var times = track.TimesUtc;
        if (utc < times[0] || utc > times[^1] || track.AzimuthDeg is null)
            return null;

        var i = 0;
        while (i + 2 < times.Count && times[i + 1] < utc)
            i++;
        var f = (utc - times[i]).TotalSeconds / Math.Max(1, (times[i + 1] - times[i]).TotalSeconds);
        var turn = ((track.AzimuthDeg[i + 1] - track.AzimuthDeg[i] + 540) % 360) - 180;
        var horizon = track.HorizonDeg is { } h ? h[i] + f * (h[i + 1] - h[i]) : 0.0;
        return (track.AltitudeDeg[i] + f * (track.AltitudeDeg[i + 1] - track.AltitudeDeg[i]), (track.AzimuthDeg[i] + f * turn + 360) % 360, horizon);
    }

    /// <summary>
    /// The dark time the Moon cannot spoil tonight (#201), on the axis from sunset (0) to sunrise (1): all of the dark window when the
    /// Moon is lit less than the blocking illumination, else the stretches with the Moon under 0° (the same rule as the engine's
    /// Moon-free hours; a Moon behind the local horizon still brightens the sky). The Moon only costs broadband, so the window is the
    /// astronomical dark, broadband's part of the night (#243).
    /// </summary>
    public static IReadOnlyList<(DateTime From, DateTime To)> MoonFree(PlanResult result)
    {
        var night = result.Plan.Night;
        if (night is not { AstronomicalDuskUtc: { } dusk, AstronomicalDawnUtc: { } dawn, MoonTrack: { } track })
            return Array.Empty<(DateTime, DateTime)>();
        if (night.Moon.IlluminationPercent < result.Limits.MoonMinIlluminationPercent)
            return new[] { (dusk, dawn) };

        // The crossings of 0° between the track's samples, read off a straight line, cut the dark window into up and down.
        var free = new List<(DateTime, DateTime)>();
        DateTime? start = null;
        var down = (MoonAt(track, dusk)?.Altitude ?? 1) <= 0;
        if (down)
            start = dusk;
        for (var i = 0; i + 1 < track.TimesUtc.Count; i++)
        {
            var (a, b) = (track.AltitudeDeg[i], track.AltitudeDeg[i + 1]);
            if ((a <= 0) == (b <= 0))
                continue;
            var at = track.TimesUtc[i] + (track.TimesUtc[i + 1] - track.TimesUtc[i]) * (a / (a - b));
            if (at <= dusk || at >= dawn)
                continue;
            if (b <= 0)
                start = at;
            else if (start is { } s)
            {
                free.Add((s, at));
                start = null;
            }
        }

        if (start is { } open)
            free.Add((open, dawn));
        return free;
    }

    public static string MoonFreeText(PlanResult result, IReadOnlyList<(DateTime From, DateTime To)> free)
    {
        var night = result.Plan.Night;
        if (night.DuskUtc is null)
            return "";
        if (night.Moon.IlluminationPercent < result.Limits.MoonMinIlluminationPercent)
            return $"Moon-free all night: the Moon is under {result.Limits.MoonMinIlluminationPercent.ToString("0", Number)} % lit.";
        if (free.Count == 0)
            return "No Moon-free dark time tonight.";

        var local = new LocalTime(result.Site.TimeZone);
        var hours = free.Sum(f => (f.To - f.From).TotalHours);
        return "Moon-free " + string.Join(", ", free.Select(f => $"{local.Clock(f.From)}–{local.Clock(f.To)}"))
            + $", {hours.ToString("0.0", Number)} h";
    }

    /// <summary>
    /// Where the Moon rises and sets on the Site's horizon, and when it clears the horizon or goes behind it (#204): a Moon that rises
    /// behind trees lights the scene only once it clears them. Events in the 24 hours from the night's local noon, in time order.
    /// </summary>
    public static (string Text, IReadOnlyList<(DateTime Utc, double Azimuth, double Altitude, string Label)> Marks) MoonHorizon(PlanResult result)
    {
        var night = result.Plan.Night;
        var local = new LocalTime(result.Site.TimeZone);
        var marks = new List<(DateTime Utc, double Azimuth, double Altitude, string Label)>();
        var parts = new List<(DateTime Utc, string Text)>();
        if (night.MoonTrack is not { AzimuthDeg: not null } track)
            return ("", marks);

        foreach (var (times, word) in new[] { (night.Moon.RiseUtc, "rises"), (night.Moon.SetUtc, "sets") })
            foreach (var utc in times)
                if (MoonAt(track, utc) is { } at)
                {
                    parts.Add((utc, $"{word} {local.Clock(utc)} in the {CompassName(at.Azimuth)} ({at.Azimuth.ToString("0", Number)}°)"));
                    marks.Add((utc, at.Azimuth, 0, $"{word} {local.Clock(utc)}"));
                }

        // Clearing or going behind a horizon that stands above 0° in the Moon's direction; a flat one adds nothing to rise and set.
        for (var i = 0; track.HorizonDeg is { } h && i + 1 < track.TimesUtc.Count; i++)
        {
            double Over(int k) => track.AltitudeDeg[k] - h[k];
            var (a, b) = (Over(i), Over(i + 1));
            if ((a <= 0) == (b <= 0) || track.AltitudeDeg[i] <= 0 && track.AltitudeDeg[i + 1] <= 0)
                continue;
            var f = a / (a - b);
            var utc = track.TimesUtc[i] + (track.TimesUtc[i + 1] - track.TimesUtc[i]) * f;
            var horizon = h[i] + f * (h[i + 1] - h[i]);
            if (horizon < 1.0)
                continue;
            var at = MoonAt(track, utc)!.Value;
            var word = b > 0 ? "clears" : "goes behind";
            parts.Add((utc, $"{word} your horizon at {local.Clock(utc)} ({horizon.ToString("0", Number)}° there)"));
            marks.Add((utc, at.Azimuth, horizon, $"{word} {local.Clock(utc)}"));
        }

        var text = parts.Count == 0 ? "" : "The Moon " + string.Join("; ", parts.OrderBy(p => p.Utc).Select(p => p.Text)) + ".";
        return (text, marks.OrderBy(m => m.Utc).ToList());
    }

    public static SkyMap? Map(PlanResult result, PickRow? picked)
    {
        var night = result.Plan.Night;
        if (night is not { Twilight: { } t, MoonTrack: { AzimuthDeg: not null } track })
            return null;

        var local = new LocalTime(result.Site.TimeZone);
        var site = result.Site;
        var horizon = site.HorizonFor(night.Night.LocalDate);
        var profile = horizon is null ? new List<ChartPoint>()
            : Enumerable.Range(0, 73).Select(i => new ChartPoint(i * 5 / 360.0, horizon.AltitudeAt(i * 5) / 90.0)).ToList();
        static ChartPoint Point(double azimuth, double altitude) => new(azimuth / 360.0, Math.Clamp(altitude, 0, 90) / 90.0);

        // A path is cut where it goes under 0° and where it wraps past north, so no line is drawn across the chart.
        static IReadOnlyList<IReadOnlyList<ChartPoint>> Paths(IEnumerable<(double Azimuth, double Altitude)> samples)
        {
            var paths = new List<IReadOnlyList<ChartPoint>>();
            List<ChartPoint>? current = null;
            double? last = null;
            foreach (var (azimuth, altitude) in samples)
            {
                if (altitude < 0 || last is { } before && Math.Abs(azimuth - before) > 180)
                {
                    if (current is { Count: > 1 })
                        paths.Add(current);
                    current = null;
                }

                last = azimuth;
                if (altitude < 0)
                    continue;
                (current ??= new List<ChartPoint>()).Add(Point(azimuth, altitude));
            }

            if (current is { Count: > 1 })
                paths.Add(current);
            return paths;
        }

        var hours = local.WholeHours(t.SunsetUtc, t.SunriseUtc);
        var moonSamples = new List<(double, double)>();
        for (var utc = t.SunsetUtc; utc <= t.SunriseUtc; utc = utc.AddMinutes(5))
            if (MoonAt(track, utc) is { } at)
                moonSamples.Add((at.Azimuth, at.Altitude));
        var moonHours = hours.Select(h => (h, at: MoonAt(track, h.Utc))).Where(x => x.at is { Altitude: >= 0 })
            .Select(x => new SkyMapMark(x.at!.Value.Azimuth / 360, x.at.Value.Altitude / 90, local.HourLabel(x.h.Utc))).ToList();

        var events = MoonHorizon(result).Marks.Where(m => m.Utc >= t.SunsetUtc && m.Utc <= t.SunriseUtc)
            .Select(m => new SkyMapMark(m.Azimuth / 360, m.Altitude / 90, m.Label)).ToList();

        IReadOnlyList<IReadOnlyList<ChartPoint>> targetPath = Array.Empty<IReadOnlyList<ChartPoint>>();
        var targetHours = new List<SkyMapMark>();
        SkyMapMark? closestMoon = null, closestTarget = null;
        string? name = null;
        if (picked is not null && result.Plan.Picks.FirstOrDefault(p => p.Target.Id == picked.Id) is { Sky: { } sky } pick && pick.Target.Kind != TargetKind.Moon)
        {
            name = picked.ShownId;
            var n = Math.Min(sky.TimesUtc.Count, Math.Min(sky.TargetAltitudeDeg.Count, sky.TargetAzimuthDeg.Count));
            targetPath = Paths(Enumerable.Range(0, n).Select(i => (sky.TargetAzimuthDeg[i], sky.TargetAltitudeDeg[i])));

            // Hour marks at the sample nearest each whole hour; the profile is sampled every minute.
            foreach (var hour in hours)
            {
                var i = Nearest(sky.TimesUtc, hour.Utc, n);
                if (sky.TargetAltitudeDeg[i] >= 0)
                    targetHours.Add(new SkyMapMark(sky.TargetAzimuthDeg[i] / 360, sky.TargetAltitudeDeg[i] / 90, local.HourLabel(hour.Utc)));
            }

            // The closest approach while both are over 0°, from their altitudes and azimuths.
            var best = (Degrees: double.MaxValue, Index: -1, Moon: (Altitude: 0.0, Azimuth: 0.0, Horizon: 0.0));
            for (var i = 0; i < n; i++)
            {
                if (sky.TargetAltitudeDeg[i] < 0 || MoonAt(track, sky.TimesUtc[i]) is not { Altitude: >= 0 } moon)
                    continue;
                var apart = Separation(sky.TargetAltitudeDeg[i], sky.TargetAzimuthDeg[i], moon.Altitude, moon.Azimuth);
                if (apart < best.Degrees)
                    best = (apart, i, moon);
            }

            if (best.Index >= 0)
            {
                closestMoon = new SkyMapMark(best.Moon.Azimuth / 360, best.Moon.Altitude / 90, "Moon");
                closestTarget = new SkyMapMark(sky.TargetAzimuthDeg[best.Index] / 360, sky.TargetAltitudeDeg[best.Index] / 90,
                    $"{Math.Floor(best.Degrees).ToString("0", Number)}° at {local.Clock(sky.TimesUtc[best.Index])}");
            }
        }

        return new SkyMap(profile, Paths(moonSamples), moonHours, targetPath, targetHours, name, closestMoon, closestTarget, events,
            horizon is null ? site.MinAltitudeDeg / 90.0 : null,
            // The limit in effect at every azimuth, drawn dotted over the real horizon (the horizon raised to the floor, or the flat minimum).
            Enumerable.Range(0, 73).Select(i => new ChartPoint(i * 5 / 360.0, UsableLimit.For(site, night.Night.LocalDate, result.Limits).AltitudeAt(i * 5) / 90.0)).ToList());
    }

    private static int Nearest(IReadOnlyList<DateTime> times, DateTime utc, int count)
    {
        var best = 0;
        for (var i = 1; i < count; i++)
            if (Math.Abs((times[i] - utc).Ticks) < Math.Abs((times[best] - utc).Ticks))
                best = i;
        return best;
    }

    /// <summary>The angle in degrees between two directions given by altitude and azimuth.</summary>
    public static double Separation(double altitude1, double azimuth1, double altitude2, double azimuth2)
    {
        const double rad = Math.PI / 180;
        var cos = Math.Sin(altitude1 * rad) * Math.Sin(altitude2 * rad)
            + Math.Cos(altitude1 * rad) * Math.Cos(altitude2 * rad) * Math.Cos((azimuth1 - azimuth2) * rad);
        return Math.Acos(Math.Clamp(cos, -1, 1)) / rad;
    }

    private static readonly string[] QuarterNames = { "New Moon", "First quarter", "Full Moon", "Last quarter" };

    /// <summary>The next four phases with their pictures (#205): new unlit, the quarters half lit on their side, full lit.</summary>
    public static IReadOnlyList<MoonPhaseItem> NextPhases(PlanResult result, MoonFacts facts)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(result.Site.TimeZone);
        return facts.NextPhases.Select(p => new MoonPhaseItem(
            QuarterNames[(int)p.Quarter],
            TimeZoneInfo.ConvertTimeFromUtc(p.Utc, zone).ToString("ddd d MMM, HH:mm", Number),
            p.Quarter switch { MoonQuarter.New => 0.0, MoonQuarter.Full => 1.0, _ => 0.5 },
            p.Quarter == MoonQuarter.LastQuarter)).ToList();
    }

    /// <summary>"Day 10.2 of 29.5; full Moon in 4 days" (#205), at the night's local midnight.</summary>
    public static string AgeText(MoonFacts facts)
    {
        var next = facts.NextPhases[0];
        var until = next.Utc - facts.Utc;
        var when = until.TotalHours < 24 ? $"in {Math.Max(1, Math.Round(until.TotalHours)).ToString("0", Number)} h"
            : $"in {Math.Round(until.TotalDays).ToString("0", Number)} day{(Math.Round(until.TotalDays) == 1 ? "" : "s")}";
        var name = QuarterNames[(int)next.Quarter];
        return $"Day {facts.AgeDays.ToString("0.0", Number)} of {facts.LunationDays.ToString("0.0", Number)}; "
            + $"{(next.Quarter is MoonQuarter.New or MoonQuarter.Full ? char.ToLowerInvariant(name[0]) + name[1..] : name.ToLowerInvariant())} {when}";
    }

    /// <summary>"384 400 km away, 0.52° across: 1 % larger than average" (#206), geocentric, at the night's local midnight.</summary>
    public static string DistanceText(MoonFacts facts)
    {
        var size = (MoonMonth.MeanDistanceKm / facts.DistanceKm - 1) * 100;
        var compare = Math.Round(size) == 0 ? "the average size" : $"{Math.Abs(size).ToString("0", Number)} % {(size > 0 ? "larger" : "smaller")} than average";
        return $"{Km(facts.DistanceKm)} away, {facts.DiameterDeg.ToString("0.00", Number)}° across: {compare}";
    }

    public static string ApsisText(PlanResult result, MoonFacts facts)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(result.Site.TimeZone);
        return string.Join("; ", new[] { facts.NextPerigee, facts.NextApogee }.OrderBy(a => a.Utc).Select(a =>
            $"{(a.Perigee ? "Perigee" : "Apogee")} {TimeZoneInfo.ConvertTimeFromUtc(a.Utc, zone).ToString("ddd d MMM", Number)}, {Km(a.DistanceKm)}"));
    }

    /// <summary>
    /// "Drawn for 23:40, the Moon highest; libration 5.1° east, 3.2° south" (#207): the instant of the large picture and the two
    /// parts of the libration, the edges of the Moon turned toward the Site, to tenths of a degree.
    /// </summary>
    public static string LibrationText(MoonView view, bool midnight, string clock)
    {
        var when = midnight ? $"Drawn for {clock}, local midnight (the Moon is not up in the dark)" : $"Drawn for {clock}, the Moon highest";
        var lon = $"{Math.Abs(view.LibrationLonDeg).ToString("0.0", Number)}° {(view.LibrationLonDeg >= 0 ? "east" : "west")}";
        var lat = $"{Math.Abs(view.LibrationLatDeg).ToString("0.0", Number)}° {(view.LibrationLatDeg >= 0 ? "north" : "south")}";
        return $"{when}; libration {lon}, {lat}";
    }

    /// <summary>
    /// Moonlight through the dark (#209): the Krisciunas and Schaefer curve toward the picked target, or the zenith with none
    /// (or the Moon) picked, every ten minutes from dusk to dawn, on the strip's axis from sunset (0) to sunrise (1). Null without a
    /// dark window. Shown only: the engine's Moon rule and the score do not use it.
    /// </summary>
    public static MoonlightCurve? Moonlight(PlanResult result, PickRow? picked)
    {
        var night = result.Plan.Night;
        if (night is not { Twilight: { } t, DuskUtc: { } dusk, DawnUtc: { } dawn })
            return null;

        (double RaHours, double DecDeg)? target = null;
        string toward = "at the zenith";
        if (picked is not null && result.Plan.Picks.FirstOrDefault(p => p.Target.Id == picked.Id) is { } pick && pick.Target.Kind != TargetKind.Moon)
        {
            target = (pick.Target.RaHours, pick.Target.DecDeg);
            toward = "toward " + picked.ShownId;
        }

        var darkness = result.Site.SkyDarkness;
        var (baseline, fromSite) = Engine.Moonlight.BaselineFor(darkness?.Value);
        var curve = Engine.Moonlight.For(result.Site, dusk, dawn, TimeSpan.FromMinutes(10), target, baseline);
        var span = (t.SunriseUtc - t.SunsetUtc).TotalHours;
        double At(DateTime utc) => (utc - t.SunsetUtc).TotalHours / span;

        var brightest = curve.Samples.Where(s => s.BrighterMag is not null).MaxBy(s => s.BrighterMag!.Value);
        var scale = Math.Max(1.0, Math.Ceiling(brightest?.BrighterMag ?? 0));

        // A line per stretch with the sky point over the horizon; a target under it has no sky to brighten.
        var segments = new List<IReadOnlyList<ChartPoint>>();
        List<ChartPoint>? current = null;
        foreach (var s in curve.Samples)
        {
            if (s.BrighterMag is not { } brighter)
            {
                current = null;
                continue;
            }

            if (current is null)
                segments.Add(current = new List<ChartPoint>());
            current.Add(new ChartPoint(At(s.Utc), brighter / scale));
        }

        var local = new LocalTime(result.Site.TimeZone);
        var baselineLabel = !fromSite ? $"dark sky {baseline.ToString("0.0", Number)}"
            : darkness!.Value.Kind == SkyDarknessKind.ManualBortle
                ? $"Bortle {darkness.Value.Value.ToString("0", Number)} ≈ SQM {baseline.ToString("0.0", Number)} (manual)"
                : $"SQM {baseline.ToString("0.00", Number)} ({darkness.Source.ToString().ToLowerInvariant()})";
        string worst;
        if (brightest is null)
            worst = $"{picked?.ShownId ?? "The target"} is under the horizon all through the dark.";
        else if (brightest.BrighterMag < 0.05)
            worst = "The Moon adds no light in the dark.";
        else
            worst = fromSite
                ? $"Brightest {local.Clock(brightest.Utc)}: {brightest.SkyMag!.Value.ToString("0.0", Number)} mag/arcsec², {brightest.BrighterMag!.Value.ToString("0.0", Number)} mag brighter"
                : $"Brightest {local.Clock(brightest.Utc)}: {brightest.BrighterMag!.Value.ToString("0.0", Number)} mag brighter than a dark sky";

        var ticks = new List<AxisTick>();
        for (var m = 0; m <= scale; m++)
            ticks.Add(new AxisTick(m / scale, fromSite ? (baseline - m).ToString("0.0", Number) : m == 0 ? "0" : $"+{m}"));

        return new MoonlightCurve(
            $"Moonlight {toward}, approximate (within about 0.3 mag)", worst, segments, ticks, baselineLabel, fromSite,
            At(dusk), At(dawn), local.WholeHours(t.SunsetUtc, t.SunriseUtc).Select(h => new AxisTick(At(h.Utc), local.HourLabel(h.Utc))).ToList());
    }

    /// <summary>Nearer is fuller, as a nearer Moon looks larger.</summary>
    public static TileGauge DistanceGauge(MoonFacts facts) =>
        new(Math.Clamp((FarthestKm - facts.DistanceKm) / (FarthestKm - ClosestKm), 0, 1), (FarthestKm - MoonMonth.MeanDistanceKm) / (FarthestKm - ClosestKm), null);

    /// <summary>The distance to the nearest 100 km, with a space between the thousands ("384 400 km").</summary>
    /// <summary>"Day 11.3 of 29.6", the value written at the start of the age bar (#388).</summary>
    public static string AgeLabel(MoonFacts facts) => $"Day {facts.AgeDays.ToString("0.0", Number)} of {facts.LunationDays.ToString("0.0", Number)}";

    /// <summary>"389 900 km, 0.51°", the value written at the start of the distance bar (#388).</summary>
    public static string DistanceLabel(MoonFacts facts) => $"{Km(facts.DistanceKm)}, {facts.DiameterDeg.ToString("0.00", Number)}°";

    public static string Km(double km) => (Math.Round(km / 100) * 100).ToString("#,0", new NumberFormatInfo { NumberGroupSeparator = " " }) + " km";
}

/// <summary>
/// A night of the month ahead (#200): its day, the Moon's picture at local midnight, its dark window and the Moon-free stretches in it
/// on a shared clock axis (0 the top, 1 the bottom), and the Moon-free hours as a number, so the fill is never the only carrier.
/// </summary>
public sealed record MonthNight(
    string Day, string Weekday, double Fraction, bool Waning, double DarkFrom, double DarkTo, IReadOnlyList<AxisSpan> Free,
    string FreeHours, bool Chosen, string Spoken)
{
    /// <summary>The clock times written beside the month, on the same axis, for faint lines across each bar.</summary>
    public IReadOnlyList<double> Clock { get; init; } = Array.Empty<double>();
}

/// <summary>
/// The weeks ahead on Sky and Moon: the next 30 nights with their phase and Moon-free dark (#200), and the dark hours and the
/// Moon-free hours of each night over twelve weeks (#202). From <see cref="MoonMonth.Nights"/>, by the astronomy alone; it samples
/// 84 nights, so the app works it out in the background.
/// </summary>
public sealed record MoonAhead(
    IReadOnlyList<MonthNight> Month,
    IReadOnlyList<AxisTick> Clock,
    IReadOnlyList<double> DarkHours,
    IReadOnlyList<double> MoonFreeHours,
    double ScaleHours,
    IReadOnlyList<AxisTick> Weeks,
    string DarkTrend,
    string NextMoonFree)
{
    public const int MonthNights = 30, WeekNights = 84;

    private static readonly CultureInfo Number = CultureInfo.InvariantCulture;

    public static IReadOnlyList<MoonNight> Compute(PlanResult result)
    {
        var first = result.Plan.Night.Night.LocalDate;
        var nights = Enumerable.Range(0, WeekNights).Select(d => NightClock.ForLocalDate(result.Site, first.AddDays(d))).ToList();
        return MoonMonth.Nights(result.Site, nights, result.Limits);
    }

    public static MoonAhead From(PlanResult result, IReadOnlyList<MoonNight> nights)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(result.Site.TimeZone);
        // A night's clock as hours after its own local noon, so 23:00 and 01:00 sit in order on every night.
        double Hours(DateTime utc, DateOnly date) =>
            (TimeZoneInfo.ConvertTimeFromUtc(utc, zone) - date.ToDateTime(new TimeOnly(12, 0))).TotalHours;

        var month = nights.Take(MonthNights).ToList();
        var dark = month.Where(n => n.DuskUtc is not null).ToList();
        var top = dark.Count == 0 ? 6.0 : Math.Floor(dark.Min(n => Hours(n.DuskUtc!.Value, n.LocalDate)));
        var bottom = dark.Count == 0 ? 18.0 : Math.Ceiling(dark.Max(n => Hours(n.DawnUtc!.Value, n.LocalDate)));
        double At(DateTime utc, DateOnly date) => (Hours(utc, date) - top) / (bottom - top);

        var clock = new List<AxisTick>();
        for (var h = top; h <= bottom; h += 2)
            clock.Add(new AxisTick((h - top) / (bottom - top), ((int)(h + 12) % 24).ToString("00", Number) + ":00"));

        var cells = month.Select((n, i) =>
        {
            var free = n.MoonFree.Select(w => new AxisSpan(At(w.StartUtc, n.LocalDate), At(w.EndUtc, n.LocalDate))).ToList();
            // Ten hours and more are written whole, so the numbers fit under narrow bars.
            var hours = n.MoonFreeHours.ToString(n.MoonFreeHours >= 9.95 ? "0" : "0.0", Number);
            var spoken = $"{n.LocalDate.ToString("ddd d MMM", Number)}: Moon {n.IlluminationPercent.ToString("0", Number)} % lit, "
                + (n.DuskUtc is null ? "no astronomical night" : $"{n.MoonFreeHours.ToString("0.0", Number)} h Moon-free of {n.DarkHours.ToString("0.0", Number)} h dark");
            return new MonthNight(
                n.LocalDate.Day.ToString(Number), n.LocalDate.ToString("ddd", Number)[..2], Math.Clamp(n.IlluminationPercent / 100, 0, 1), n.Waning,
                n.DuskUtc is { } dusk ? At(dusk, n.LocalDate) : 0, n.DawnUtc is { } dawn ? At(dawn, n.LocalDate) : 0, free, hours, i == 0, spoken)
            {
                Clock = clock.Select(c => c.At).ToList(),
            };
        }).ToList();

        var darkHours = nights.Select(n => n.DarkHours).ToList();
        var freeHours = nights.Select(n => n.MoonFreeHours).ToList();
        var weeks = nights.Select((n, i) => (n, i)).Where(x => x.n.LocalDate.DayOfWeek == DayOfWeek.Monday)
            .Select(x => new AxisTick(x.i / (double)nights.Count, x.n.LocalDate.ToString("d MMM", Number))).ToList();

        return new MoonAhead(cells, clock, darkHours, freeHours, Math.Max(1, Math.Ceiling(darkHours.DefaultIfEmpty(0).Max())), weeks,
            Trend(nights), NextFree(nights, result.Limits.SaturationHours));
    }

    /// <summary>"12.1 h dark tonight; longest 13.4 h on Mon 21 Dec; 12.9 h on Sun 24 Jan" (#202).</summary>
    private static string Trend(IReadOnlyList<MoonNight> nights)
    {
        if (nights.Count == 0)
            return "";
        string Say(MoonNight n) => $"{n.DarkHours.ToString("0.0", Number)} h on {n.LocalDate.ToString("ddd d MMM", Number)}";
        var parts = new List<string> { $"{nights[0].DarkHours.ToString("0.0", Number)} h dark tonight" };
        var longest = nights.MaxBy(n => n.DarkHours)!;
        var shortest = nights.MinBy(n => n.DarkHours)!;
        if (longest != nights[0] && longest != nights[^1])
            parts.Add("longest " + Say(longest));
        else if (shortest != nights[0] && shortest != nights[^1])
            parts.Add("shortest " + Say(shortest));
        parts.Add(Say(nights[^1]));
        return string.Join("; ", parts);
    }

    /// <summary>
    /// The next night (tonight included) with Moon-free dark for the hours a night's score counts as full (the saturation hours): the
    /// next long broadband window (#200).
    /// </summary>
    private static string NextFree(IReadOnlyList<MoonNight> nights, double fullHours)
    {
        var full = fullHours.ToString("0", Number);
        var next = nights.Take(MonthNights).FirstOrDefault(n => n.MoonFreeHours >= fullHours);
        return next is null ? $"No night in the next {MonthNights} has {full} h Moon-free."
            : next == nights[0] ? $"Tonight has {next.MoonFreeHours.ToString("0.0", Number)} h Moon-free."
            : $"Next night with {full} h Moon-free: {next.LocalDate.ToString("ddd d MMM", Number)}, {next.MoonFreeHours.ToString("0.0", Number)} h.";
    }
}
