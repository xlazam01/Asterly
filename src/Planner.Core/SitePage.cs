using System.Collections.Concurrent;
using System.Globalization;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One line of the declination reach: the declination, its longest stretch above the limit, and that stretch's level.</summary>
public sealed record ReachRow(double DeclinationDeg, double Hours, bool NeverSets, SignalLevel Level);

/// <summary>
/// A target tonight in the dark (Site page): as shares of the dark, the time it clears the limit and the time it is up but behind it,
/// with its level by the clear hours (the Target signal's scale) and the hours as text.
/// </summary>
public sealed record HorizonCostRow(string Name, double ClearShare, double BehindShare, SignalLevel Level, string Text, bool IsCurrent);

/// <summary>The current target's declination on the dome and the reach chart.</summary>
public sealed record ReachMarker(string Name, double DeclinationDeg, IReadOnlyList<HorizonPoint> Circle, string Text)
{
    /// <summary>What the chart writes at the target's line (#388): "NGC0224 +41° · 12.0 h", or "never sets" in place of the hours.</summary>
    public string Label { get; init; } = Name;
}

/// <summary>A declination the reach chart names with a line across it (#388): where it starts to clear the limit, where it clears it for 6 hours, where it never sets.</summary>
public enum ReachTickKind { Clears, Full, NeverSets }

public sealed record ReachTick(double DeclinationDeg, ReachTickKind Kind, string Label);

/// <summary>A point of a path over the sky tonight, and whether it is clear of the limit there (for the Moon: over the horizon).</summary>
public sealed record PathPoint(double AzimuthDeg, double AltitudeDeg, bool Clear);

/// <summary>A whole local hour on a path, where it is drawn with its label ("23").</summary>
public sealed record PathTick(double AzimuthDeg, double AltitudeDeg, string Label);

/// <summary>Tonight's path of the current target or the Moon over the dome (#212), from dusk to dawn, with its whole hours.</summary>
public sealed record NightPath(string Name, IReadOnlyList<PathPoint> Points, IReadOnlyList<PathTick> Hours);

/// <summary>An older (or later) dated Horizon of the Site (#213), drawn as an outline under the one in effect, with its open sky.</summary>
public sealed record HorizonOutline(string Label, IReadOnlyList<HorizonPoint> Points, string Text);

/// <summary>
/// The sky darkness on the Bortle scale (#214): the position from 1 (darkest) to 9, the level (green for a sky the engine counts as
/// dark, yellow to Bortle 6, red above), and the value as written. Null on the page when no sky darkness is known.
/// </summary>
public sealed record DarknessScale(double Bortle, SignalLevel Level, string Text);

/// <summary>
/// The astronomical dark of every night of tonight's year at the Site (#216): hours per night from 1 January, the month starts, where
/// tonight falls (0 to 1), and the longest and shortest nights in words.
/// </summary>
public sealed record DarkYear(IReadOnlyList<double> Hours, IReadOnlyList<AxisTick> Months, double TonightAt, string Text);

/// <summary>
/// Today, Site (#109): what this place lets you image. The limit (the Horizon in effect raised to the floor, or else the flat minimum
/// altitude, which a Horizon replaces: PICK-006, #244) round the compass and over the whole sky as a dome, the share of the sky it leaves open as a 0 to 10
/// signal, how long each declination stays above it, and what it costs the current and recent targets tonight. A Stellarium spherical
/// landscape for the Site, when there is one, is the photo behind the strip and the dome. The location, its sky darkness, its light
/// domes and the Horizon are edited in Settings, Sites.
/// </summary>
public sealed record SitePage(
    string Name,
    string Coordinates,
    string Elevation,
    string TimeZone,
    string Pier,
    string Horizon,
    IReadOnlyList<HorizonPoint> Limit,
    double? FlatMinimumDeg,
    double StripTopDeg,
    TrafficScore OpenSky,
    string SectorsText,
    IReadOnlyList<ReachRow> Reach,
    IReadOnlyList<string> ReachText,
    ReachMarker? Marker,
    HorizonPoint Pole,
    IReadOnlyList<HorizonPoint> Equator,
    IReadOnlyList<HorizonCostRow> Costs,
    string CostsHeading,
    StellariumLandscape? Landscape,
    string? LandscapeText,
    string SkyDarkness)
{
    /// <summary>Hours above the limit at which a declination or a target reads green: the Target signal's 10 x hours / 6.</summary>
    private const double FullHours = 6.0;
    private const int MostCosts = 8;

    /// <summary>The current target's row of tonight's cost, for the Site panel; null when there is no current target.</summary>
    public HorizonCostRow? CurrentCost => Costs.FirstOrDefault(c => c.IsCurrent);

    /// <summary>Tonight's path of the current target over the dome (#212); null without a fixed target or a dark.</summary>
    public NightPath? TargetPath { get; init; }

    /// <summary>Tonight's path of the Moon over the dome (#212), from dusk to dawn; null without a dark.</summary>
    public NightPath? MoonPath { get; init; }

    /// <summary>The Site has a Horizon in effect on the night (#397): without one and without devices the page offers the Site settings.</summary>
    public bool HasHorizon { get; init; }

    /// <summary>The Site's other dated horizons (#213), oldest first.</summary>
    public IReadOnlyList<HorizonOutline> History { get; init; } = Array.Empty<HorizonOutline>();

    /// <summary>The sky darkness on the Bortle scale (#214); null when not set.</summary>
    public DarknessScale? Darkness { get; init; }

    /// <summary>Where light pollution glows over the horizon (#215), entered in Settings, Sites.</summary>
    public IReadOnlyList<LightDome> LightDomes { get; init; } = Array.Empty<LightDome>();

    /// <summary>The Limit row as a short value (#388): "30° flat" without a horizon file, else "horizon 10° to 40°".</summary>
    public string LimitShort { get; init; } = "";

    /// <summary>The named lines across the reach chart (#388), lowest declination first.</summary>
    public IReadOnlyList<ReachTick> ReachTicks { get; init; } = Array.Empty<ReachTick>();

    /// <summary>The limit where the meridian meets it, south then north (#217): "S 18°, N 11°".</summary>
    public string MeridianText { get; init; } = "";

    /// <summary>The year's dark at this latitude (#216).</summary>
    public DarkYear? Year { get; init; }

    public static SitePage From(PlanResult result, PickRow? picked = null, IReadOnlyList<string>? recent = null, StellariumLandscape? landscape = null)
    {
        var site = result.Site;
        var number = CultureInfo.InvariantCulture;
        var date = result.Plan.Night.Night.LocalDate;
        var horizon = site.HorizonFor(date);
        string Deg(double value) => value.ToString("0", number) + "°";
        string Exact(double value) => value.ToString("0.####", number) + "°";

        var rules = result.Limits;
        var limit = Enumerable.Range(0, 361).Select(az => new HorizonPoint(az, SiteSky.LimitAt(site, date, az, rules))).ToList();
        var highest = limit.Max(p => p.AltitudeDeg);
        var text = horizon is null
            ? $"No horizon file: targets must be {Deg(site.MinAltitudeDeg)} up everywhere."
            : $"Horizon from {horizon.EffectiveFrom.ToString("yyyy-MM-dd", number)}, {horizon.Points.Count} point{(horizon.Points.Count == 1 ? "" : "s")}, "
              + $"{Deg(horizon.Points.Min(p => p.AltitudeDeg))} to {Deg(horizon.Points.Max(p => p.AltitudeDeg))}. "
              + $"The limit is the higher of it and the {Deg(rules.HorizonFloorDeg)} floor; it replaces the {Deg(site.MinAltitudeDeg)} minimum altitude.";

        var open = SiteSky.OpenFraction(site, date, rules);
        var score = SiteSky.OpenScore(open);
        var sectors = SiteSky.Sectors(site, date, rules);
        var lowest = sectors.MinBy(s => s.MeanLimitDeg)!;
        var tallest = sectors.MaxBy(s => s.MeanLimitDeg)!;

        var reach = SiteSky.Reach(site, date, thresholds: rules)
            .Select(r => new ReachRow(r.DeclinationDeg, r.Hours, r.NeverSets, Favourability.Level(LevelScore(r.Hours))))
            .ToList();

        var pick = picked is null ? null : result.Plan.Picks.FirstOrDefault(p => p.Target.Id == picked.Id && p.Target.Kind == TargetKind.Fixed);
        ReachMarker? marker = null;
        if (pick is not null)
        {
            var dec = pick.Target.DecDeg;
            var row = reach.MinBy(r => Math.Abs(r.DeclinationDeg - dec))!;
            marker = new ReachMarker(
                pick.Target.Id, dec, SiteSky.Circle(site, dec),
                $"{pick.Target.Id} at {Signed(dec)}: " + (row.NeverSets ? "never sets" : $"up to {row.Hours.ToString("0.0", number)} h above the limit in a turn of the sky"))
            {
                Label = $"{pick.Target.Id} {Signed(dec)} · " + (row.NeverSets ? "never sets" : $"{row.Hours.ToString("0.0", number)} h"),
            };
        }

        var north = site.LatitudeDeg >= 0;
        var night = result.Plan.Night;
        var dark = night is { DuskUtc: { } dusk, DawnUtc: { } dawn } ? (dawn - dusk).TotalHours : 0;
        var picks = CostPicks(result, picked, recent);

        return new SitePage(
            site.Name,
            $"{Exact(Math.Abs(site.LatitudeDeg))} {(north ? "N" : "S")}, {Exact(Math.Abs(site.LongitudeDeg))} {(site.LongitudeDeg >= 0 ? "E" : "W")}",
            $"{site.ElevationM.ToString("0", number)} m",
            site.TimeZone,
            site.Pier == PierType.Permanent ? "permanent" : "portable",
            text,
            limit,
            horizon is null ? site.MinAltitudeDeg : null,
            // The strip shows the low sky in detail: 45° when the limit fits under it with room, else the next 15° step.
            Math.Min(90, Math.Max(45, Math.Ceiling((highest + 10) / 15) * 15)),
            new TrafficScore("Open sky", score, Favourability.Level(score), $"{(open * 100).ToString("0", number)} % of the sky is above the limit"),
            Math.Round(tallest.MeanLimitDeg) == Math.Round(lowest.MeanLimitDeg)
                ? $"{Deg(lowest.MeanLimitDeg)} all round"
                : $"Lowest {lowest.Name} {Deg(lowest.MeanLimitDeg)}, highest {tallest.Name} {Deg(tallest.MeanLimitDeg)}",
            reach,
            DescribeReach(reach),
            marker,
            new HorizonPoint(north ? 0 : 180, Math.Abs(site.LatitudeDeg)),
            SiteSky.Circle(site, 0),
            CostRows(site, night, picks, picked?.Id, dark, rules),
            dark > 0 ? $"Tonight in the dark, {dark.ToString("0.0", number)} h: clear of the limit, behind it" : "Tonight has no dark",
            landscape,
            landscape is null ? null : $"Stellarium landscape \"{landscape.Name}\"",
            SkyDarknessText.Describe(site.SkyDarkness, result.SiteAsFiled.SkyDarkness))
        {
            TargetPath = pick is null ? null : TargetPathOf(result, pick),
            MoonPath = MoonPathOf(result),
            History = HistoryOf(site, horizon),
            HasHorizon = horizon is not null,
            Darkness = DarknessOf(site.SkyDarkness),
            LightDomes = site.LightDomes ?? Array.Empty<LightDome>(),
            LimitShort = horizon is null ? $"{Deg(site.MinAltitudeDeg)} flat" : $"horizon {Deg(horizon.Points.Min(p => p.AltitudeDeg))} to {Deg(horizon.Points.Max(p => p.AltitudeDeg))}",
            ReachTicks = ReachTicksOf(reach),
            MeridianText = $"S {Deg(SiteSky.LimitAt(site, date, 180, rules))}, N {Deg(SiteSky.LimitAt(site, date, 0, rules))}",
            Year = YearOf(site, date),
        };
    }

    internal static string Signed(double value) =>
        (value > 0 ? "+" : value < 0 ? "−" : "") + Math.Abs(value).ToString("0", CultureInfo.InvariantCulture) + "°";

    private static int LevelScore(double hours) => (int)Math.Clamp(Math.Floor(10 * hours / FullHours + 1e-9), 0, 10);

    /// <summary>The same three declinations as <see cref="DescribeReach"/>, as lines for the chart with their short names (#388).</summary>
    private static IReadOnlyList<ReachTick> ReachTicksOf(IReadOnlyList<ReachRow> reach)
    {
        var ticks = new List<ReachTick>();
        if (reach.FirstOrDefault(r => r.Hours > 0) is { } rises)
            ticks.Add(new ReachTick(rises.DeclinationDeg, ReachTickKind.Clears, $"clears {Signed(rises.DeclinationDeg)}"));
        if (reach.FirstOrDefault(r => r.Hours >= FullHours) is { } full)
            ticks.Add(new ReachTick(full.DeclinationDeg, ReachTickKind.Full, $"{FullHours.ToString("0", CultureInfo.InvariantCulture)} h from {Signed(full.DeclinationDeg)}"));
        if (reach.FirstOrDefault(r => r.NeverSets) is { } never)
            ticks.Add(new ReachTick(never.DeclinationDeg, ReachTickKind.NeverSets, $"never sets {Signed(never.DeclinationDeg)}"));
        return ticks.OrderBy(t => t.DeclinationDeg).ToList();
    }

    /// <summary>Where the reach starts, where it is long enough to read green, and where the sky never takes it under the limit.</summary>
    private static IReadOnlyList<string> DescribeReach(IReadOnlyList<ReachRow> reach)
    {
        var lines = new List<string>();
        if (reach.FirstOrDefault(r => r.Hours > 0) is { } rises)
            lines.Add($"Clears the limit from {Signed(rises.DeclinationDeg)}");
        else
            lines.Add("No declination clears the limit");
        if (reach.FirstOrDefault(r => r.Hours >= FullHours) is { } full)
            lines.Add($"{FullHours.ToString("0", CultureInfo.InvariantCulture)} h or more from {Signed(full.DeclinationDeg)}");
        if (reach.FirstOrDefault(r => r.NeverSets) is { } never)
            lines.Add($"Never sets from {Signed(never.DeclinationDeg)}");
        return lines;
    }

    /// <summary>The current target first, then the recent ones, as many as fit; a target not in tonight's plan is left out.</summary>
    internal static IReadOnlyList<Pick> CostPicks(PlanResult result, PickRow? picked, IReadOnlyList<string>? recent)
    {
        var ids = new List<string>();
        if (picked is not null)
            ids.Add(picked.Id);
        ids.AddRange((recent ?? Array.Empty<string>()).Where(id => !ids.Contains(id)));
        return ids
            .Select(id => result.Plan.Picks.FirstOrDefault(p => p.Target.Id == id))
            .Where(p => p is { Target.Kind: TargetKind.Fixed })
            .Take(MostCosts)
            .Select(p => p!)
            .ToList();
    }

    /// <summary>Each target's dark hours at a Site, as shares of <paramref name="scaleHours"/> (the dark, or the longer of two darks).</summary>
    internal static IReadOnlyList<HorizonCostRow> CostRows(Site site, NightSummary night, IReadOnlyList<Pick> picks, string? currentId, double scaleHours, Thresholds? thresholds = null)
    {
        if (scaleHours <= 0 || night.DuskUtc is null)
            return Array.Empty<HorizonCostRow>();

        var number = CultureInfo.InvariantCulture;
        var costs = SiteSky.Tonight(site, night, picks.Select(p => p.Target).ToList(), thresholds);
        return picks.Zip(costs, (pick, cost) => new HorizonCostRow(
            $"{pick.Target.Id} {pick.Target.Name}".Trim(),
            cost.ClearHours / scaleHours,
            cost.BehindHours / scaleHours,
            Favourability.Level(LevelScore(cost.ClearHours)),
            cost.AboveGroundHours <= 0
                ? "not up in the dark"
                : $"{cost.ClearHours.ToString("0.0", number)} h clear, {cost.BehindHours.ToString("0.0", number)} h behind",
            pick.Target.Id == currentId)).ToList();
    }

    /// <summary>The target's samples from dusk to dawn (the chart profile is every ten minutes from sunset to sunrise).</summary>
    private static NightPath? TargetPathOf(PlanResult result, Pick pick)
    {
        if (result.Plan.Night is not { DuskUtc: { } dusk, DawnUtc: { } dawn })
            return null;

        if (pick.Sky is not { } profile)
            return null;
        var points = new List<(DateTime Utc, PathPoint Point)>();
        for (var i = 0; i < profile.TimesUtc.Count; i++)
            if (profile.TimesUtc[i] >= dusk && profile.TimesUtc[i] <= dawn)
                points.Add((profile.TimesUtc[i], new PathPoint(profile.TargetAzimuthDeg[i], profile.TargetAltitudeDeg[i], profile.TargetAltitudeDeg[i] >= profile.LimitDeg[i])));
        return points.Count < 2 ? null : new NightPath(pick.Target.Id, points.Select(p => p.Point).ToList(), Hours(result, points));
    }

    /// <summary>The Moon from dusk to dawn, clear while it is over the horizon in its direction (it lights the sky there).</summary>
    private static NightPath? MoonPathOf(PlanResult result)
    {
        if (result.Plan.Night is not { DuskUtc: { } dusk, DawnUtc: { } dawn, MoonTrack: { AzimuthDeg: { } azimuths } track })
            return null;

        var points = new List<(DateTime Utc, PathPoint Point)>();
        for (var i = 0; i < track.TimesUtc.Count; i++)
            if (track.TimesUtc[i] >= dusk && track.TimesUtc[i] <= dawn)
                points.Add((track.TimesUtc[i], new PathPoint(azimuths[i], track.AltitudeDeg[i], track.AltitudeDeg[i] >= (track.HorizonDeg?[i] ?? 0))));
        return points.Count < 2 || points.All(p => p.Point.AltitudeDeg < 0) ? null : new NightPath("Moon", points.Select(p => p.Point).ToList(), Hours(result, points));
    }

    /// <summary>The whole local hours along a path, placed between the samples either side, where it is up.</summary>
    private static IReadOnlyList<PathTick> Hours(PlanResult result, List<(DateTime Utc, PathPoint Point)> points)
    {
        var local = new LocalTime(result.Site.TimeZone);
        var ticks = new List<PathTick>();
        foreach (var (utc, hour) in local.WholeHours(points[0].Utc, points[^1].Utc))
        {
            var after = points.FindIndex(1, p => p.Utc >= utc);
            if (after < 1)
                continue;
            var (t0, a) = points[after - 1];
            var (t1, b) = points[after];
            var f = (utc - t0).TotalSeconds / Math.Max(1, (t1 - t0).TotalSeconds);
            var turn = ((b.AzimuthDeg - a.AzimuthDeg + 540) % 360) - 180;
            var altitude = a.AltitudeDeg + (b.AltitudeDeg - a.AltitudeDeg) * f;
            if (altitude > 0)
                ticks.Add(new PathTick((a.AzimuthDeg + turn * f + 360) % 360, altitude, hour.ToString("00", CultureInfo.InvariantCulture)));
        }

        return ticks;
    }

    private static IReadOnlyList<HorizonOutline> HistoryOf(Site site, Horizon? inEffect) =>
        (site.Horizons ?? Array.Empty<Horizon>())
            .Where(h => h != inEffect)
            .OrderBy(h => h.EffectiveFrom)
            .Select(h =>
            {
                var from = h.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return new HorizonOutline(
                    from,
                    Enumerable.Range(0, 361).Select(az => new HorizonPoint(az, h.AltitudeAt(az))).ToList(),
                    $"From {from}: {(SiteSky.OpenFraction(h) * 100).ToString("0", CultureInfo.InvariantCulture)} % open");
            })
            .ToList();

    /// <summary>
    /// The usual SQM to Bortle steps (Bortle's classes as commonly tabulated against SQM readings); approximate, as the scale is a
    /// description rather than a measurement. The level follows the engine's dark-sky rule (SkyDarknessRules), which picks filters.
    /// </summary>
    public static DarknessScale? DarknessOf(Sourced<SkyDarkness>? darkness)
    {
        if (darkness?.Value is not { } value)
            return null;

        var number = CultureInfo.InvariantCulture;
        double bortle;
        string text;
        if (value.Kind == SkyDarknessKind.ManualBortle)
        {
            bortle = Math.Clamp(value.Value, 1, 9);
            text = $"Bortle {value.Value.ToString("0.#", number)}";
        }
        else
        {
            bortle = value.Value switch
            {
                >= 21.99 => 1, >= 21.89 => 2, >= 21.69 => 3, >= 20.49 => 4, >= 19.50 => 5, >= 18.94 => 6, >= 18.38 => 7, >= 17.80 => 8, _ => 9,
            };
            text = $"SQM {value.Value.ToString("0.00", number)}, about Bortle {bortle.ToString("0", number)}";
        }

        var level = SkyDarknessRules.IsDark(darkness) == true ? SignalLevel.Green : bortle <= 6 ? SignalLevel.Yellow : SignalLevel.Red;
        return new DarknessScale(bortle, level, text);
    }

    private static readonly ConcurrentDictionary<string, IReadOnlyList<double>> Years = new();

    /// <summary>Every night of the year, worked out once per Site position and year (some 730 searches for the Sun).</summary>
    private static DarkYear YearOf(Site site, DateOnly tonight)
    {
        var number = CultureInfo.InvariantCulture;
        var first = new DateOnly(tonight.Year, 1, 1);
        var days = DateTime.IsLeapYear(tonight.Year) ? 366 : 365;
        var dates = Enumerable.Range(0, days).Select(first.AddDays).ToList();
        var key = FormattableString.Invariant($"{site.LatitudeDeg}|{site.LongitudeDeg}|{site.ElevationM}|{site.TimeZone}|{tonight.Year}");
        var hours = Years.GetOrAdd(key, _ => SiteSky.DarkHours(site, dates.Select(d => NightClock.ForLocalDate(site, d))));

        string Day(DateOnly d) => d.ToString("d MMM", number);
        var longest = hours.Select((h, i) => (h, i)).MaxBy(x => x.h);
        var text = $"Longest dark {longest.h.ToString("0.0", number)} h on {Day(dates[longest.i])}";
        var none = hours.Select((h, i) => (h, i)).Where(x => x.h <= 0).Select(x => x.i).ToList();
        if (none.Count > 0)
            text += none.Count == 1
                ? $"; no astronomical night on {Day(dates[none[0]])}"
                : $"; no astronomical night from {Day(dates[none[0]])} to {Day(dates[none[^1]])}";
        else
        {
            var shortest = hours.Select((h, i) => (h, i)).MinBy(x => x.h);
            text += $", shortest {shortest.h.ToString("0.0", number)} h on {Day(dates[shortest.i])}";
        }

        var months = Enumerable.Range(1, 12)
            .Select(m => new AxisTick((new DateOnly(tonight.Year, m, 1).DayNumber - first.DayNumber) / (double)days, new DateOnly(tonight.Year, m, 1).ToString("MMM", number)))
            .ToList();
        return new DarkYear(hours, months, (tonight.DayNumber - first.DayNumber + 0.5) / days, text);
    }
}
