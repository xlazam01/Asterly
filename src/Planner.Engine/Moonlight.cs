using CosineKitty;

namespace Planner.Engine;

/// <summary>
/// The sky's V-band brightness at one instant of the night (#209): the Moon's and the target's altitude, the angle between them, the
/// Moon's phase angle, the Moon's added light in nanolamberts and the sky in mag/arcsec² with it, and how much brighter that is
/// than the baseline. The Moon adds nothing while it is under 0°. Null brightness while the target is under 0°.
/// </summary>
public sealed record MoonlightSample(
    DateTime Utc,
    double MoonAltitudeDeg,
    double TargetAltitudeDeg,
    double SeparationDeg,
    double PhaseAngleDeg,
    double? MoonNanoLamberts,
    double? SkyMag,
    double? BrighterMag);

/// <summary>The night's moonlight, sampled from dusk to dawn, and the dark sky it is measured against.</summary>
public sealed record MoonlightNight(IReadOnlyList<MoonlightSample> Samples, double BaselineMag);

/// <summary>
/// Moonlight through the night (#209, owner 2026-11-16): the Krisciunas and Schaefer (1991) model of the Moon's scattered light in
/// the V band, for a target or for the zenith. Approximate, within about 0.3 mag. Shown only: it changes no rule and no score.
/// Checked against DESI specsim's <c>krisciunas_schaefer</c> with Astropy geometry (tools/golden/moonlight.py).
/// </summary>
public static class Moonlight
{
    private const double Rad = Math.PI / 180.0;

    /// <summary>The default V-band extinction coefficient, mag per airmass.</summary>
    public const double DefaultExtinction = 0.20;

    /// <summary>The dark sky the curve is measured against when the Site has no sky darkness, mag/arcsec² (V).</summary>
    public const double DarkSkyMag = 21.6;

    /// <summary>
    /// The SQM value that stands for each Bortle class, 1 to 9: the middle of the usual SQM steps the Site page places SQM readings in
    /// (21.99, 21.89, 21.69, 20.49, 19.50, 18.94, 18.38, 17.80), 22.0 for class 1 and 17.5 for class 9.
    /// </summary>
    private static readonly double[] BortleSqm = { 22.0, 21.94, 21.79, 21.09, 20.0, 19.22, 18.66, 18.09, 17.5 };

    /// <summary>
    /// The sky the curve is measured against (owner, 2026-11-16): the Site's SQM, a Bortle class converted by the usual steps (the
    /// value stays manual), or the dark sky of 21.6 mag/arcsec² when the Site has none.
    /// </summary>
    public static (double Mag, bool FromSite) BaselineFor(SkyDarkness? darkness) => darkness switch
    {
        null => (DarkSkyMag, false),
        { Kind: SkyDarknessKind.ManualBortle } d => (BortleSqm[(int)Math.Clamp(Math.Round(d.Value), 1, 9) - 1], true),
        { } d => (d.Value, true),
    };

    /// <summary>A V-band surface brightness in mag/arcsec² as nanolamberts (Krisciunas and Schaefer's eq. 1 and its inverse).</summary>
    public static double NanoLamberts(double magPerArcsec2) => 34.08 * Math.Exp(20.7233 - 0.92104 * magPerArcsec2);

    public static double Magnitude(double nanoLamberts) => (20.7233 - Math.Log(nanoLamberts / 34.08)) / 0.92104;

    /// <summary>The airmass of Krisciunas and Schaefer's eq. 3, for a zenith distance in degrees.</summary>
    public static double Airmass(double zenithDeg) => 1.0 / Math.Sqrt(1.0 - 0.96 * Math.Pow(Math.Sin(zenithDeg * Rad), 2));

    /// <summary>
    /// The Moon's scattered light in nanolamberts at a point of the sky (Krisciunas and Schaefer, eqs. 15, 20 and 21): the Moon's
    /// illuminance from its phase angle, the Rayleigh and Mie scattering at the angle from the Moon, the Moon's light dimmed by the
    /// air toward it and the share scattered along the line of sight. Both zenith distances must be under 90°.
    /// </summary>
    public static double MoonNanoLamberts(double phaseAngleDeg, double moonZenithDeg, double skyZenithDeg, double separationDeg, double extinction)
    {
        var alpha = Math.Abs(phaseAngleDeg);
        var illuminance = Math.Pow(10, -0.4 * (3.84 + 0.026 * alpha + 4e-9 * Math.Pow(alpha, 4)));
        var cos = Math.Cos(separationDeg * Rad);
        var scattering = Math.Pow(10, 5.36) * (1.06 + cos * cos) + Math.Pow(10, 6.15 - separationDeg / 40.0);
        return scattering * illuminance * Math.Pow(10, -0.4 * extinction * Airmass(moonZenithDeg))
            * (1 - Math.Pow(10, -0.4 * extinction * Airmass(skyZenithDeg)));
    }

    /// <summary>
    /// The moonlight from <paramref name="fromUtc"/> to <paramref name="toUtc"/> every <paramref name="step"/>, toward a target
    /// (J2000 right ascension in hours and declination) or the zenith when none is given, against the baseline sky.
    /// </summary>
    public static MoonlightNight For(
        Site site, DateTime fromUtc, DateTime toUtc, TimeSpan step, (double RaHours, double DecDeg)? target, double baselineMag,
        double extinction = DefaultExtinction)
    {
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        var baseline = NanoLamberts(baselineMag);
        var samples = new List<MoonlightSample>();
        for (var utc = fromUtc; ; utc = utc + step < toUtc ? utc + step : toUtc)
        {
            samples.Add(At(observer, utc, target, baseline, baselineMag, extinction));
            if (utc >= toUtc)
                break;
        }

        return new MoonlightNight(samples, baselineMag);
    }

    private static MoonlightSample At(Observer observer, DateTime utc, (double RaHours, double DecDeg)? target, double baseline, double baselineMag, double extinction)
    {
        var time = new AstroTime(utc);
        var moonEq = Astronomy.Equator(Body.Moon, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
        var moon = Astronomy.Horizon(time, observer, moonEq.ra, moonEq.dec, Refraction.None);

        double altitude, azimuth;
        if (target is { } t)
        {
            // J2000 to the equator of date, then to the Site's horizon, as the rest of the engine does.
            var j2000 = new Spherical(t.DecDeg, t.RaHours * 15.0, 1.0);
            var ofDate = Astronomy.RotateVector(Astronomy.Rotation_EQJ_EQD(time), Astronomy.VectorFromSphere(j2000, time));
            var eq = Astronomy.EquatorFromVector(ofDate);
            var sky = Astronomy.Horizon(time, observer, eq.ra, eq.dec, Refraction.None);
            (altitude, azimuth) = (sky.altitude, sky.azimuth);
        }
        else
            (altitude, azimuth) = (90.0, 0.0);

        var separation = Separation(altitude, azimuth, moon.altitude, moon.azimuth);
        var phase = Astronomy.Illumination(Body.Moon, time).phase_angle;
        if (altitude <= 0)
            return new MoonlightSample(utc, moon.altitude, altitude, separation, phase, null, null, null);

        var added = moon.altitude > 0 ? MoonNanoLamberts(phase, 90 - moon.altitude, 90 - altitude, separation, extinction) : 0.0;
        var skyMag = Magnitude(baseline + added);
        return new MoonlightSample(utc, moon.altitude, altitude, separation, phase, added, skyMag, baselineMag - skyMag);
    }

    private static double Separation(double altitude1, double azimuth1, double altitude2, double azimuth2)
    {
        var cos = Math.Sin(altitude1 * Rad) * Math.Sin(altitude2 * Rad)
            + Math.Cos(altitude1 * Rad) * Math.Cos(altitude2 * Rad) * Math.Cos((azimuth1 - azimuth2) * Rad);
        return Math.Acos(Math.Clamp(cos, -1, 1)) / Rad;
    }
}
