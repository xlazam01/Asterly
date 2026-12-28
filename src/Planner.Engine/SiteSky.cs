namespace Planner.Engine;

/// <summary>One compass sector of a Site's limit: N, NE, E and so on, 45 degrees wide and centred on its direction.</summary>
public sealed record LimitSector(string Name, double CentreDeg, double MeanLimitDeg);

/// <summary>
/// How long a declination stays above a Site's limit in one turn of the sky, in hours of clock time (a sidereal day is 23.93 h).
/// <see cref="Hours"/> is the longest continuous stretch; <see cref="NeverSets"/> when it never goes under the limit.
/// </summary>
public sealed record DeclinationReach(double DeclinationDeg, double Hours, bool NeverSets);

/// <summary>A target tonight in astronomical darkness: hours above the ground (altitude 0), and hours that also clear the Site's limit.</summary>
public sealed record HorizonCost(string TargetId, double AboveGroundHours, double ClearHours)
{
    public double BehindHours => Math.Max(0, AboveGroundHours - ClearHours);
}

/// <summary>
/// The sky a Site leaves open, by its limit (<see cref="UsableLimit"/>, PICK-006): the Horizon in effect on the date raised to the
/// floor, or else the flat minimum altitude. Open sky and reach are geometry alone, the same every night; the horizon cost is tonight's.
/// </summary>
public static class SiteSky
{
    private const double Degrees = Math.PI / 180.0;
    private const double SiderealToClock = 0.99726957;
    private const int TurnSamples = 1440; // one sample per sidereal minute

    /// <summary>The altitude a target must clear at an azimuth (north through east) on that date.</summary>
    public static double LimitAt(Site site, DateOnly date, double azimuthDeg, Thresholds? thresholds = null) =>
        UsableLimit.For(site, date, thresholds).AltitudeAt(azimuthDeg);

    /// <summary>
    /// The share of the sky above the limit by solid angle: over each degree of azimuth, the sky above altitude h is 1 - sin h of the
    /// hemisphere's slice, so the open share is the mean of 1 - sin(limit). A flat 30 degrees leaves half the sky.
    /// </summary>
    public static double OpenFraction(Site site, DateOnly date, Thresholds? thresholds = null)
    {
        var limits = LimitTable(UsableLimit.For(site, date, thresholds), 360);
        return limits.Average(h => 1 - Math.Sin(Math.Clamp(h, 0, 90) * Degrees));
    }

    /// <summary>The open share above one Horizon (#213: an older horizon of the Site), by the same rule.</summary>
    public static double OpenFraction(Horizon horizon) =>
        Enumerable.Range(0, 360).Average(az => 1 - Math.Sin(Math.Clamp(horizon.AltitudeAt(az), 0, 90) * Degrees));

    /// <summary>The open share as a 0 to 10 score, rounded down so it never reads better than the sky (docs/adr/0005).</summary>
    public static int OpenScore(double fraction) => (int)Math.Clamp(Math.Floor(fraction * 10 + 1e-9), 0, 10);

    /// <summary>The mean limit in each of the eight compass sectors, from N clockwise.</summary>
    public static IReadOnlyList<LimitSector> Sectors(Site site, DateOnly date, Thresholds? thresholds = null)
    {
        var limit = UsableLimit.For(site, date, thresholds);
        var names = new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        return names.Select((name, i) =>
        {
            var centre = i * 45.0;
            var mean = Enumerable.Range(-22, 45).Average(d => limit.AltitudeAt(centre + d));
            return new LimitSector(name, centre, mean);
        }).ToList();
    }

    /// <summary>
    /// For each declination from -90 to +90 degrees in whole steps: the longest stretch above the limit in one turn of the sky. The
    /// altitude and azimuth come from the hour angle on a sidereal-minute grid, geometric (no refraction), as in the night's plan.
    /// </summary>
    public static IReadOnlyList<DeclinationReach> Reach(Site site, DateOnly date, double stepDeg = 1, Thresholds? thresholds = null)
    {
        var limits = LimitTable(UsableLimit.For(site, date, thresholds), ReachAzimuthSteps);
        var result = new List<DeclinationReach>();
        for (var dec = -90.0; dec <= 90.0 + 1e-9; dec += stepDeg)
            result.Add(ReachFrom(site, limits, dec));
        return result;
    }

    /// <summary>One declination's longest stretch above the limit in one turn of the sky, by the same rule as <see cref="Reach"/>.</summary>
    public static DeclinationReach ReachOf(Site site, DateOnly date, double declinationDeg, Thresholds? thresholds = null) =>
        ReachFrom(site, LimitTable(UsableLimit.For(site, date, thresholds), ReachAzimuthSteps), declinationDeg);

    /// <summary>
    /// Whether a target can be imaged at the Site at all (#297), from its declination's reach (<see cref="ReachOf"/>): it stays above
    /// the limit for at least the smallest usable window (PICK-003) in one turn of the sky. Geometry alone, the same every night: a
    /// target that fails it is never usable there.
    /// </summary>
    public static bool Possible(DeclinationReach reach, Thresholds? thresholds = null) =>
        reach.Hours * 60.0 >= (thresholds ?? Thresholds.Default).MinimumWindowMinutes;

    private const int ReachAzimuthSteps = 1440;

    private static DeclinationReach ReachFrom(Site site, double[] limits, double dec)
    {
        var sinLat = Math.Sin(site.LatitudeDeg * Degrees);
        var cosLat = Math.Cos(site.LatitudeDeg * Degrees);
        var sinDec = Math.Sin(dec * Degrees);
        var cosDec = Math.Cos(dec * Degrees);
        var above = new bool[TurnSamples];
        for (var i = 0; i < TurnSamples; i++)
        {
            var hourAngle = (i * 360.0 / TurnSamples - 180.0) * Degrees;
            var (altitude, azimuth) = AltAz(sinLat, cosLat, sinDec, cosDec, hourAngle);
            above[i] = altitude >= LimitFrom(limits, azimuth);
        }

        var all = above.All(a => a);
        var longest = all ? TurnSamples : LongestCircularRun(above);
        return new DeclinationReach(dec, longest * 24.0 / TurnSamples * SiderealToClock, all);
    }

    /// <summary>
    /// Tonight's cost of the limit for each target, in the night's dark (nautical, #243) only, with no weather and no Moon: the hours it is above
    /// the ground and the hours it also clears the limit. The difference is what the Horizon (or the minimum altitude) takes.
    /// </summary>
    public static IReadOnlyList<HorizonCost> Tonight(Site site, NightSummary night, IReadOnlyList<Target> targets, Thresholds? thresholds = null)
    {
        if (night.DuskUtc is not { } dusk || night.DawnUtc is not { } dawn)
            return targets.Select(t => new HorizonCost(t.Id, 0, 0)).ToList();

        var sky = new NightSky(site, dusk, dawn);
        var limit = UsableLimit.For(site, night.Night.LocalDate, thresholds);
        return targets.Select(target =>
        {
            var track = sky.Track(target, withAzimuth: true, withMoonBlocking: false);
            var ground = new double[track.Altitudes.Length];
            var limits = limit.Along(track.Altitudes.Length, track.AzimuthsDeg).Select(l => Math.Max(0, l)).ToArray();
            return new HorizonCost(
                target.Id,
                NightPlanner.HoursOf(UsableWindows.Find(sky.TimesUtc, track.Altitudes, ground)),
                NightPlanner.HoursOf(UsableWindows.Find(sky.TimesUtc, track.Altitudes, limits)));
        }).ToList();
    }

    /// <summary>
    /// The astronomical dark of each Night (#216): hours from dusk to dawn, the Sun 18 degrees down, found as for the night's plan;
    /// 0 for a Night with no astronomical darkness.
    /// </summary>
    public static IReadOnlyList<double> DarkHours(Site site, IEnumerable<Night> nights)
    {
        var observer = new CosineKitty.Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        return nights.Select(night =>
        {
            var dusk = CosineKitty.Astronomy.SearchAltitude(
                CosineKitty.Body.Sun, observer, CosineKitty.Direction.Set, new CosineKitty.AstroTime(night.SearchStartUtc), 1.0, -18.0);
            var dawn = dusk is null ? null : NightPlanner.DawnAfter(observer, dusk);
            return dusk is null || dawn is null ? 0.0 : (dawn.ToUtcDateTime() - dusk.ToUtcDateTime()).TotalHours;
        }).ToList();
    }

    /// <summary>A declination's circle round the sky, one point per degree of hour angle from -180 to +180, below the ground included.</summary>
    public static IReadOnlyList<HorizonPoint> Circle(Site site, double declinationDeg)
    {
        var sinLat = Math.Sin(site.LatitudeDeg * Degrees);
        var cosLat = Math.Cos(site.LatitudeDeg * Degrees);
        var sinDec = Math.Sin(declinationDeg * Degrees);
        var cosDec = Math.Cos(declinationDeg * Degrees);
        return Enumerable.Range(-180, 361).Select(h =>
        {
            var (altitude, azimuth) = AltAz(sinLat, cosLat, sinDec, cosDec, h * Degrees);
            return new HorizonPoint(azimuth, altitude);
        }).ToList();
    }

    /// <summary>Altitude and azimuth (north through east) in degrees for an hour angle in radians.</summary>
    internal static (double AltitudeDeg, double AzimuthDeg) AltAz(double sinLat, double cosLat, double sinDec, double cosDec, double hourAngle)
    {
        var sinAlt = sinLat * sinDec + cosLat * cosDec * Math.Cos(hourAngle);
        var altitude = Math.Asin(Math.Clamp(sinAlt, -1, 1)) / Degrees;
        var y = -cosDec * Math.Sin(hourAngle);
        var x = cosLat * sinDec - sinLat * cosDec * Math.Cos(hourAngle);
        var azimuth = Math.Atan2(y, x) / Degrees;
        return (altitude, (azimuth + 360.0) % 360.0);
    }

    private static double[] LimitTable(UsableLimit limit, int steps) =>
        Enumerable.Range(0, steps).Select(i => limit.AltitudeAt(i * 360.0 / steps)).ToArray();

    private static double LimitFrom(double[] table, double azimuthDeg)
    {
        var at = azimuthDeg / 360.0 * table.Length;
        var i = (int)Math.Floor(at) % table.Length;
        var next = (i + 1) % table.Length;
        var fraction = at - Math.Floor(at);
        return table[i] + (table[next] - table[i]) * fraction;
    }

    private static int LongestCircularRun(bool[] above)
    {
        // Start counting after a sample below the limit, so a stretch over the end of the turn is counted whole.
        var start = Array.IndexOf(above, false);
        if (start < 0)
            return above.Length;

        int longest = 0, run = 0;
        for (var k = 1; k <= above.Length; k++)
        {
            if (above[(start + k) % above.Length])
                longest = Math.Max(longest, ++run);
            else
                run = 0;
        }

        return longest;
    }
}
