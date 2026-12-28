using CosineKitty;

namespace Planner.Engine;

/// <summary>What a target does over the Night, one value per sample. Azimuths and Moon blocking only when asked for.</summary>
internal sealed record TargetTrack(double[] Altitudes, double[]? AzimuthsDeg, bool[]? MoonBlocked);

/// <summary>
/// The sky over a Site sampled once a minute between dusk and dawn (Season samples every five minutes, #111). Time-dependent work (precession,
/// sidereal time, the Moon) is done once per sample so thousands of targets can be evaluated cheaply.
/// </summary>
internal sealed class NightSky
{
    private const double Degrees = Math.PI / 180.0;
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(1);

    private readonly Observer _observer;
    private readonly double _sinLat;
    private readonly double _cosLat;
    private readonly double[] _theta;     // local apparent sidereal time in radians
    private readonly double[] _sinTheta;
    private readonly double[] _cosTheta;
    private readonly double[][] _eqjToEqd; // row-major 3x3 per sample
    private MoonSamples? _moon;
    private readonly Horizon? _horizon;

    public DateTime[] TimesUtc { get; }

    /// <param name="horizon">The Site's Horizon for this Night: the Moon is up only above it at its own azimuth (#250); above 0
    /// degrees without one.</param>
    public NightSky(Site site, DateTime duskUtc, DateTime dawnUtc, TimeSpan? step = null, Horizon? horizon = null)
    {
        _horizon = horizon;
        var every = step ?? Step;
        var times = new List<DateTime>();
        for (var t = duskUtc; t < dawnUtc; t += every)
            times.Add(t);
        times.Add(dawnUtc);
        TimesUtc = times.ToArray();

        _observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        _sinLat = Math.Sin(site.LatitudeDeg * Degrees);
        _cosLat = Math.Cos(site.LatitudeDeg * Degrees);
        _theta = new double[TimesUtc.Length];
        _sinTheta = new double[TimesUtc.Length];
        _cosTheta = new double[TimesUtc.Length];
        _eqjToEqd = new double[TimesUtc.Length][];

        for (var i = 0; i < TimesUtc.Length; i++)
        {
            var time = new AstroTime(TimesUtc[i]);
            var thetaDeg = Astronomy.SiderealTime(time) * 15.0 + site.LongitudeDeg;
            _theta[i] = thetaDeg * Degrees;
            _sinTheta[i] = Math.Sin(thetaDeg * Degrees);
            _cosTheta[i] = Math.Cos(thetaDeg * Degrees);

            var rotation = Astronomy.Rotation_EQJ_EQD(time).rot;
            _eqjToEqd[i] = new[]
            {
                rotation[0, 0], rotation[1, 0], rotation[2, 0],
                rotation[0, 1], rotation[1, 1], rotation[2, 1],
                rotation[0, 2], rotation[1, 2], rotation[2, 2],
            };
        }
    }

    /// <summary>
    /// Geometric altitude in degrees (no refraction) at each sample; the azimuth from north through east when asked
    /// for (to look up a Horizon); and, for a broadband fixed target, whether the Moon blocks it at each sample.
    /// </summary>
    public TargetTrack Track(Target target, bool withAzimuth, bool withMoonBlocking, Thresholds? thresholds = null)
    {
        var limits = thresholds ?? Thresholds.Default;
        if (target.Kind == TargetKind.Moon)
        {
            var moon = Moon();
            return new TargetTrack(moon.AltitudeDeg, withAzimuth ? moon.AzimuthDeg : null, null);
        }

        var ra = target.RaHours * 15.0 * Degrees;
        var dec = target.DecDeg * Degrees;
        double vx = Math.Cos(dec) * Math.Cos(ra), vy = Math.Cos(dec) * Math.Sin(ra), vz = Math.Sin(dec);

        var moonSamples = withMoonBlocking ? Moon() : null;
        var avoidance = withMoonBlocking ? MoonAvoidanceDeg(limits) : 0.0;
        var altitudes = new double[TimesUtc.Length];
        var azimuths = withAzimuth ? new double[TimesUtc.Length] : null;
        var blocked = withMoonBlocking ? new bool[TimesUtc.Length] : null;
        for (var i = 0; i < altitudes.Length; i++)
        {
            var (altitude, azimuth) = Sample(i, vx, vy, vz, withAzimuth: azimuths is not null);
            altitudes[i] = altitude;
            if (azimuths is not null)
                azimuths[i] = azimuth;
            if (blocked is not null && moonSamples is not null)
            {
                var (x, y, z) = Rotate(i, vx, vy, vz);
                var dot = x * moonSamples.X[i] + y * moonSamples.Y[i] + z * moonSamples.Z[i];
                var separationDeg = Math.Acos(Math.Clamp(dot, -1.0, 1.0)) / Degrees;
                blocked[i] = CouldBlock(moonSamples, i, limits) && separationDeg < avoidance;
            }
        }

        return new TargetTrack(altitudes, azimuths, blocked);
    }

    /// <summary>
    /// The least angle in degrees between the Moon and a fixed target over the samples (from <paramref name="fromUtc"/> to
    /// <paramref name="toUtc"/> when given), wherever the Moon is; null for the Moon.
    /// </summary>
    public double? ClosestMoonDeg(Target target, DateTime? fromUtc = null, DateTime? toUtc = null)
    {
        if (target.Kind == TargetKind.Moon)
            return null;

        var moon = Moon();
        var ra = target.RaHours * 15.0 * Degrees;
        var dec = target.DecDeg * Degrees;
        double vx = Math.Cos(dec) * Math.Cos(ra), vy = Math.Cos(dec) * Math.Sin(ra), vz = Math.Sin(dec);
        var largestDot = -1.0;
        for (var i = 0; i < TimesUtc.Length; i++)
        {
            if (TimesUtc[i] < fromUtc || TimesUtc[i] > toUtc)
                continue;

            var (x, y, z) = Rotate(i, vx, vy, vz);
            largestDot = Math.Max(largestDot, x * moon.X[i] + y * moon.Y[i] + z * moon.Z[i]);
        }

        return Math.Acos(Math.Clamp(largestDot, -1.0, 1.0)) / Degrees;
    }

    /// <summary>
    /// The least angle in degrees between a fixed target and the Moon over the samples from <paramref name="fromUtc"/> to before
    /// <paramref name="toUtc"/> when the Moon could block it (up and lit at least the blocking illumination); null when it never
    /// could in that span, and for the Moon itself.
    /// </summary>
    public double? ClosestBlockingMoonDeg(Target target, DateTime fromUtc, DateTime toUtc, Thresholds limits)
    {
        if (target.Kind == TargetKind.Moon)
            return null;

        var moon = Moon();
        var ra = target.RaHours * 15.0 * Degrees;
        var dec = target.DecDeg * Degrees;
        double vx = Math.Cos(dec) * Math.Cos(ra), vy = Math.Cos(dec) * Math.Sin(ra), vz = Math.Sin(dec);
        double? largestDot = null;
        for (var i = 0; i < TimesUtc.Length; i++)
        {
            if (TimesUtc[i] < fromUtc || TimesUtc[i] >= toUtc || !CouldBlock(moon, i, limits))
                continue;

            var (x, y, z) = Rotate(i, vx, vy, vz);
            largestDot = Math.Max(largestDot ?? -1.0, x * moon.X[i] + y * moon.Y[i] + z * moon.Z[i]);
        }

        return largestDot is { } dot ? Math.Acos(Math.Clamp(dot, -1.0, 1.0)) / Degrees : null;
    }

    /// <summary>
    /// Hours when the Moon cannot block anything: below the horizon or less lit than the blocking illumination, sample by sample (an
    /// interval counts when its first sample is Moon-free).
    /// </summary>
    public double MoonFreeHours(Thresholds limits)
    {
        var moon = Moon();
        var free = 0.0;
        for (var i = 0; i + 1 < TimesUtc.Length; i++)
            if (!CouldBlock(moon, i, limits))
                free += (TimesUtc[i + 1] - TimesUtc[i]).TotalHours;

        return free;
    }

    /// <summary>The same Moon-free time as <see cref="MoonFreeHours"/>, as the stretches it falls in (#200).</summary>
    public List<UsableWindow> MoonFreeRuns(Thresholds limits)
    {
        var moon = Moon();
        var free = new bool[TimesUtc.Length];
        for (var i = 0; i < free.Length; i++)
            free[i] = !CouldBlock(moon, i, limits);

        return UsableWindows.Runs(TimesUtc, free).Where(r => r.EndUtc > r.StartUtc).ToList();
    }

    private const int ProfileStepSamples = 10;

    /// <summary>
    /// The Moon's altitude and azimuth at about one sample in ten, always including the last, for charts, with the horizon profile
    /// at that azimuth (0 without a horizon).
    /// </summary>
    public MoonTrack MoonTrack(Horizon? horizon = null)
    {
        var moon = Moon();
        var keep = new List<int>();
        for (var i = 0; i < TimesUtc.Length; i += ProfileStepSamples)
            keep.Add(i);
        if (keep[^1] != TimesUtc.Length - 1)
            keep.Add(TimesUtc.Length - 1);

        return new MoonTrack(
            keep.Select(i => TimesUtc[i]).ToArray(),
            keep.Select(i => moon.AltitudeDeg[i]).ToArray(),
            keep.Select(i => moon.AzimuthDeg[i]).ToArray(),
            keep.Select(i => horizon?.AltitudeAt(moon.AzimuthDeg[i]) ?? 0.0).ToArray());
    }

    /// <summary>
    /// The target's altitude, the altitude it must reach, and the Moon's altitude at about one sample in ten, always including
    /// the last, for drawing a chart. Only those samples are worked out, so it is cheap for many targets. The limit is the usable
    /// limit at the target's azimuth at each sample: the flat minimum, or the higher of the Horizon and the floor.
    /// </summary>
    public SkyProfile Profile(Target target, UsableLimit limit, IReadOnlyList<UsableWindow> moonBlocked, Thresholds? thresholds = null)
    {
        var limits = thresholds ?? Thresholds.Default;
        var keep = new List<int>();
        for (var i = 0; i < TimesUtc.Length; i += ProfileStepSamples)
            keep.Add(i);
        if (keep[^1] != TimesUtc.Length - 1)
            keep.Add(TimesUtc.Length - 1);

        var moon = Moon();
        var altitudes = new double[keep.Count];
        var azimuths = new double[keep.Count];
        double[]? separations = null;
        if (target.Kind == TargetKind.Moon)
        {
            for (var k = 0; k < keep.Count; k++)
                (altitudes[k], azimuths[k]) = (moon.AltitudeDeg[keep[k]], moon.AzimuthDeg[keep[k]]);
        }
        else
        {
            var ra = target.RaHours * 15.0 * Degrees;
            var dec = target.DecDeg * Degrees;
            double vx = Math.Cos(dec) * Math.Cos(ra), vy = Math.Cos(dec) * Math.Sin(ra), vz = Math.Sin(dec);
            separations = new double[keep.Count];
            for (var k = 0; k < keep.Count; k++)
            {
                var i = keep[k];
                (altitudes[k], azimuths[k]) = Sample(i, vx, vy, vz, withAzimuth: true);
                var (x, y, z) = Rotate(i, vx, vy, vz);
                separations[k] = CouldBlock(moon, i, limits)
                    ? Math.Acos(Math.Clamp(x * moon.X[i] + y * moon.Y[i] + z * moon.Z[i], -1.0, 1.0)) / Degrees
                    : double.NaN;
            }
        }

        return new SkyProfile(
            keep.Select(i => TimesUtc[i]).ToArray(),
            altitudes,
            limit.Along(altitudes.Length, azimuths),
            keep.Select(i => moon.AltitudeDeg[i]).ToArray(),
            moonBlocked,
            azimuths,
            MoonSeparationDeg: separations);
    }

    /// <summary>A J2000 direction turned into the equator of date at one sample.</summary>
    private (double X, double Y, double Z) Rotate(int i, double vx, double vy, double vz)
    {
        var m = _eqjToEqd[i];
        return (m[0] * vx + m[1] * vy + m[2] * vz, m[3] * vx + m[4] * vy + m[5] * vz, m[6] * vx + m[7] * vy + m[8] * vz);
    }

    /// <summary>Altitude, and when asked azimuth (north through east), of a fixed direction at one sample.</summary>
    private (double Altitude, double Azimuth) Sample(int i, double vx, double vy, double vz, bool withAzimuth)
    {
        var (x, y, z) = Rotate(i, vx, vy, vz);
        var cosDecCosH = x * _cosTheta[i] + y * _sinTheta[i];
        var sinAlt = _sinLat * z + _cosLat * cosDecCosH;
        var altitude = Math.Asin(Math.Clamp(sinAlt, -1.0, 1.0)) / Degrees;
        if (!withAzimuth)
            return (altitude, 0.0);

        // Azimuth from north through east: atan2(-cos(dec) sin(H), sin(dec) cos(lat) - cos(dec) cos(H) sin(lat)).
        var cosDecSinH = x * _sinTheta[i] - y * _cosTheta[i];
        var azimuth = Math.Atan2(-cosDecSinH, z * _cosLat - cosDecCosH * _sinLat) / Degrees;
        return (altitude, (azimuth + 360.0) % 360.0);
    }
    /// <summary>
    /// When the target rises through hour angle zero (upper culmination), where a German equatorial mount flips shortly
    /// after. Null when that is outside the Night, or the target is then below the altitude it needs to be usable at
    /// (limit per sample, as for the usable windows).
    /// </summary>
    public DateTime? MeridianCrossing(Target target, double[] altitudes, double[] limits)
    {
        if (RawCrossing(target) is not { } crossing)
            return null;

        var altitude = altitudes[crossing.Index] + (altitudes[crossing.Index + 1] - altitudes[crossing.Index]) * crossing.Fraction;
        var limit = limits[crossing.Index] + (limits[crossing.Index + 1] - limits[crossing.Index]) * crossing.Fraction;
        return altitude >= limit ? crossing.Time : null;
    }

    /// <summary>
    /// The stretches of the Night when the target is west of the meridian (positive hour angle). A German mount has
    /// flipped by then, so the camera is turned half a revolution against its position east of the meridian; flats must
    /// match the orientation a frame was taken in.
    /// </summary>
    public List<UsableWindow> WestOfMeridian(Target target)
    {
        var hourAngle = HourAngles(target);
        var west = new bool[TimesUtc.Length];
        for (var i = 0; i < west.Length; i++)
            west[i] = hourAngle(i) > 0;

        return UsableWindows.Runs(TimesUtc, west);
    }

    private readonly record struct Crossing(int Index, double Fraction, DateTime Time);

    /// <summary>
    /// The hour angle (radians, -pi to pi) at each sample. A fixed target's right ascension of date hardly changes in one
    /// night, so it is worked out once; the Moon's does change, so it is taken per sample.
    /// </summary>
    private Func<int, double> HourAngles(Target target)
    {
        static double Wrap(double h)
        {
            h %= 2 * Math.PI;
            return h > Math.PI ? h - 2 * Math.PI : h < -Math.PI ? h + 2 * Math.PI : h;
        }

        if (target.Kind == TargetKind.Moon)
        {
            var moon = Moon();
            return i => Wrap(_theta[i] - Math.Atan2(moon.Y[i], moon.X[i]));
        }

        var middle = _eqjToEqd[TimesUtc.Length / 2];
        var ra = target.RaHours * 15.0 * Degrees;
        var dec = target.DecDeg * Degrees;
        double vx = Math.Cos(dec) * Math.Cos(ra), vy = Math.Cos(dec) * Math.Sin(ra), vz = Math.Sin(dec);
        var rightAscension = Math.Atan2(
            middle[3] * vx + middle[4] * vy + middle[5] * vz, middle[0] * vx + middle[1] * vy + middle[2] * vz);
        return i => Wrap(_theta[i] - rightAscension);
    }

    private Crossing? RawCrossing(Target target)
    {
        var hourAngle = HourAngles(target);
        var before = hourAngle(0);
        for (var i = 0; i < TimesUtc.Length - 1; i++)
        {
            var after = hourAngle(i + 1);
            if (before < 0 && after >= 0 && after - before < Math.PI / 2)
            {
                var fraction = -before / (after - before);
                return new Crossing(i, fraction, TimesUtc[i] + TimeSpan.FromTicks((long)((TimesUtc[i + 1] - TimesUtc[i]).Ticks * fraction)));
            }

            before = after;
        }

        return null;
    }

    /// <summary>
    /// The Moon avoidance angle of this Night (#250): the Lorentzian of the Moon's elongation at the middle of the sampled span,
    /// one value for the whole Night, the one the plan shows.
    /// </summary>
    public double MoonAvoidanceDeg(Thresholds limits) =>
        MoonRules.AvoidanceAt(TimesUtc[0] + (TimesUtc[^1] - TimesUtc[0]) / 2, limits);

    /// <summary>The Moon could block at this sample: over the Horizon at its azimuth (above 0 without one) and lit enough.</summary>
    private static bool CouldBlock(MoonSamples moon, int i, Thresholds limits) =>
        moon.Up[i] && moon.IlluminationPercent[i] >= limits.MoonMinIlluminationPercent;

    private sealed record MoonSamples(
        double[] AltitudeDeg, double[] AzimuthDeg, double[] IlluminationPercent, double[] X, double[] Y, double[] Z, bool[] Up);

    /// <summary>The Moon's topocentric position of date and its illumination at each sample, computed on first use.</summary>
    private MoonSamples Moon()
    {
        if (_moon is not null)
            return _moon;

        var n = TimesUtc.Length;
        var samples = new MoonSamples(new double[n], new double[n], new double[n], new double[n], new double[n], new double[n], new bool[n]);
        for (var i = 0; i < n; i++)
        {
            var time = new AstroTime(TimesUtc[i]);
            var equator = Astronomy.Equator(Body.Moon, time, _observer, EquatorEpoch.OfDate, Aberration.Corrected);
            var horizon = Astronomy.Horizon(time, _observer, equator.ra, equator.dec, Refraction.None);
            samples.AltitudeDeg[i] = horizon.altitude;
            samples.AzimuthDeg[i] = horizon.azimuth;
            samples.Up[i] = horizon.altitude > (_horizon?.AltitudeAt(horizon.azimuth) ?? 0.0);
            samples.IlluminationPercent[i] = Astronomy.Illumination(Body.Moon, time).phase_fraction * 100.0;

            var raRad = equator.ra * 15.0 * Degrees;
            var decRad = equator.dec * Degrees;
            samples.X[i] = Math.Cos(decRad) * Math.Cos(raRad);
            samples.Y[i] = Math.Cos(decRad) * Math.Sin(raRad);
            samples.Z[i] = Math.Sin(decRad);
        }

        return _moon = samples;
    }
}

