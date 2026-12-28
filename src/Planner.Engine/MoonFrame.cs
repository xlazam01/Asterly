using CosineKitty;

namespace Planner.Engine;

/// <summary>A named feature of the Moon's near side at its selenographic longitude (east positive) and latitude, in degrees.</summary>
public sealed record MoonFeature(string Name, double LonDeg, double LatDeg);

/// <summary>A feature near the shadow line (#208): how far into the lit side it lies, in degrees of selenographic longitude.</summary>
public sealed record TerminatorFeature(MoonFeature Feature, double IntoLitDeg, bool Morning);

/// <summary>
/// The Moon's body-fixed frame as seen from a Site at one instant (#207, #208), topocentric, in the Moon's mean-Earth frame:
/// the libration (the selenographic point at the centre of the disc), the sub-solar point, the Sun's selenographic colongitude
/// and the lit fraction. Checked against JPL Horizons (tools/golden/moon_frame.py) to 0.1°.
/// </summary>
public sealed record MoonView(
    DateTime Utc,
    double LibrationLonDeg,
    double LibrationLatDeg,
    double SubSolarLonDeg,
    double SubSolarLatDeg,
    double LitFraction,
    bool Waning)
{
    /// <summary>The Sun's selenographic colongitude, 90° minus the sub-solar longitude, 0 to 360.</summary>
    public double ColongitudeDeg => Wrap360(90.0 - SubSolarLonDeg);

    /// <summary>How far the disc is turned from the mean centre: the angle between the mean centre and the centre of the disc.</summary>
    public double LibrationDeg =>
        Math.Acos(Math.Clamp(Math.Cos(LibrationLatDeg * MoonFrame.Rad) * Math.Cos(LibrationLonDeg * MoonFrame.Rad), -1, 1)) / MoonFrame.Rad;

    internal static double Wrap360(double deg) => ((deg % 360) + 360) % 360;
}

/// <summary>
/// The Moon's frame for Sky and Moon's picture (#207, #208). The libration starts from Astronomy Engine's geocentric
/// <see cref="Astronomy.Libration"/> and adds the parallax from the Site (the diurnal libration, up to about 1°), worked out in the
/// IAU rotation model of the Moon (<see cref="Astronomy.RotationAxis"/>). The sub-solar point comes from the same rotation model.
/// </summary>
public static class MoonFrame
{
    internal const double Rad = Math.PI / 180.0;

    /// <summary>"On the terminator": the feature's centre lies 0° to this far into the lit side, in selenographic longitude (owner, 2026-11-16).</summary>
    public const double TerminatorBandDeg = 8.0;

    /// <summary>At most this many names, nearest the line first.</summary>
    public const int MaxTerminatorFeatures = 6;

    /// <summary>
    /// The named craters and ranges of MoonPicture's near side (the picture's own list), at their IAU selenographic coordinates.
    /// </summary>
    public static readonly IReadOnlyList<MoonFeature> Features = new MoonFeature[]
    {
        new("Tycho", -11.4, -43.3), new("Copernicus", -20.1, 9.6), new("Kepler", -38.0, 8.1), new("Aristarchus", -47.5, 23.7),
        new("Plato", -9.4, 51.6), new("Archimedes", -4.0, 29.7), new("Aristoteles", 17.4, 50.2), new("Eudoxus", 16.3, 44.3),
        new("Posidonius", 29.9, 31.8), new("Proclus", 46.8, 16.1), new("Langrenus", 61.0, -8.9), new("Petavius", 60.4, -25.3),
        new("Theophilus", 26.3, -11.4), new("Cyrillus", 24.0, -13.2), new("Catharina", 23.6, -18.0), new("Ptolemaeus", -1.8, -9.2),
        new("Alphonsus", -2.8, -13.4), new("Arzachel", -1.9, -18.3), new("Clavius", -14.1, -58.6), new("Maginus", -6.3, -50.0),
        new("Longomontanus", -21.8, -49.6), new("Gassendi", -40.0, -17.5), new("Schickard", -54.6, -44.4), new("Grimaldi", -68.3, -5.2),
        new("Bullialdus", -22.2, -20.7), new("Eratosthenes", -11.3, 14.5),
        new("Montes Apenninus", -3.7, 18.9), new("Montes Alpes", -0.8, 46.4), new("Montes Caucasus", 10.0, 38.4),
    };

    /// <summary>The frame at an instant, seen from the Site.</summary>
    public static MoonView At(Site site, DateTime utc)
    {
        var time = new AstroTime(utc);
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);

        // Vectors from the Moon's centre, J2000 equator (EQJ), in AU.
        var moon = Astronomy.GeoMoon(time);
        var toEarth = new AstroVector(-moon.x, -moon.y, -moon.z, time);
        var site0 = Astronomy.ObserverVector(time, observer, EquatorEpoch.J2000);
        var toSite = new AstroVector(site0.x - moon.x, site0.y - moon.y, site0.z - moon.z, time);
        var sun = Astronomy.HelioVector(Body.Moon, time);
        var toSun = new AstroVector(-sun.x, -sun.y, -sun.z, time);

        var axis = Astronomy.RotationAxis(Body.Moon, time);
        var (siteLon, siteLat) = BodyFixed(axis, toSite);
        var (earthLon, earthLat) = BodyFixed(axis, toEarth);
        var (sunLon, sunLat) = BodyFixed(axis, toSun);

        // Astronomy Engine's geocentric libration plus the parallax from the Site, the topocentric point less the geocentric one.
        var libration = Astronomy.Libration(time);
        var lon = Wrap180(libration.elon + Wrap180(siteLon - earthLon));
        var lat = libration.elat + (siteLat - earthLat);

        // The lit fraction seen from the Site, from the phase angle between the Site and the Sun as seen from the Moon.
        var phase = Math.Acos(Math.Clamp(Dot(toSite, toSun) / (toSite.Length() * toSun.Length()), -1, 1));
        return new MoonView(utc, lon, lat, Wrap180(sunLon), sunLat, (1 + Math.Cos(phase)) / 2, Astronomy.MoonPhase(time) > 180.0);
    }

    /// <summary>
    /// The instant the picture is drawn for (owner, 2026-11-16): when the Moon is highest between dusk and dawn; local midnight when it
    /// is not up (above 0° geometric altitude) at any time in between.
    /// </summary>
    public static DateTime InstantFor(Site site, DateTime duskUtc, DateTime dawnUtc, DateTime localMidnightUtc)
    {
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        double Altitude(DateTime utc)
        {
            var time = new AstroTime(utc);
            var equ = Astronomy.Equator(Body.Moon, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
            return Astronomy.Horizon(time, observer, equ.ra, equ.dec, Refraction.None).altitude;
        }

        // The highest point is the upper culmination inside the window, or one of its ends.
        var candidates = new List<DateTime> { duskUtc, dawnUtc };
        var culmination = Astronomy.SearchHourAngle(Body.Moon, observer, 0.0, new AstroTime(duskUtc.AddDays(-0.6)), +1);
        for (var i = 0; i < 3 && culmination.time.ToUtcDateTime() <= dawnUtc; i++)
        {
            var at = culmination.time.ToUtcDateTime();
            if (at >= duskUtc)
                candidates.Add(at);
            culmination = Astronomy.SearchHourAngle(Body.Moon, observer, 0.0, culmination.time.AddDays(0.5), +1);
        }

        var best = candidates.MaxBy(Altitude);
        return Altitude(best) > 0 ? best : localMidnightUtc;
    }

    /// <summary>
    /// The features on the shadow line (#208): their centre 0° to <see cref="TerminatorBandDeg"/> of selenographic longitude into the
    /// lit side of the morning or the evening terminator, on the side of the Moon turned to the Site, nearest the line first, at most
    /// <see cref="MaxTerminatorFeatures"/>.
    /// </summary>
    public static IReadOnlyList<TerminatorFeature> OnTerminator(MoonView view)
    {
        var morning = -view.ColongitudeDeg;          // the sunrise line
        var evening = 180.0 - view.ColongitudeDeg;   // the sunset line
        var found = new List<TerminatorFeature>();
        foreach (var feature in Features)
        {
            if (!Visible(view, feature))
                continue;
            var intoMorning = Wrap180(feature.LonDeg - morning);
            var intoEvening = Wrap180(evening - feature.LonDeg);
            if (intoMorning is >= 0 and <= TerminatorBandDeg)
                found.Add(new TerminatorFeature(feature, intoMorning, true));
            else if (intoEvening is >= 0 and <= TerminatorBandDeg)
                found.Add(new TerminatorFeature(feature, intoEvening, false));
        }

        return found.OrderBy(f => f.IntoLitDeg).ThenBy(f => f.Feature.Name, StringComparer.Ordinal).Take(MaxTerminatorFeatures).ToList();
    }

    /// <summary>Whether a feature is on the hemisphere turned to the observer.</summary>
    public static bool Visible(MoonView view, MoonFeature feature)
    {
        double l = view.LibrationLonDeg * Rad, b = view.LibrationLatDeg * Rad, lon = feature.LonDeg * Rad, lat = feature.LatDeg * Rad;
        return Math.Sin(b) * Math.Sin(lat) + Math.Cos(b) * Math.Cos(lat) * Math.Cos(lon - l) > 0;
    }

    /// <summary>The selenographic longitude (east positive, -180 to 180) and latitude of a direction from the Moon's centre (EQJ).</summary>
    private static (double Lon, double Lat) BodyFixed(AxisInfo axis, AstroVector v)
    {
        // The pole, the ascending node of the Moon's equator on the J2000 equator, and the prime meridian turned by the spin angle.
        double ra = axis.ra * 15.0 * Rad, dec = axis.dec * Rad, w = axis.spin * Rad;
        var pole = (X: Math.Cos(dec) * Math.Cos(ra), Y: Math.Cos(dec) * Math.Sin(ra), Z: Math.Sin(dec));
        var node = (X: -Math.Sin(ra), Y: Math.Cos(ra), Z: 0.0);
        var third = (X: pole.Y * node.Z - pole.Z * node.Y, Y: pole.Z * node.X - pole.X * node.Z, Z: pole.X * node.Y - pole.Y * node.X);
        var x = (X: Math.Cos(w) * node.X + Math.Sin(w) * third.X, Y: Math.Cos(w) * node.Y + Math.Sin(w) * third.Y, Z: Math.Cos(w) * node.Z + Math.Sin(w) * third.Z);
        var y = (X: pole.Y * x.Z - pole.Z * x.Y, Y: pole.Z * x.X - pole.X * x.Z, Z: pole.X * x.Y - pole.Y * x.X);

        var length = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        double px = (v.x * x.X + v.y * x.Y + v.z * x.Z) / length, py = (v.x * y.X + v.y * y.Y + v.z * y.Z) / length,
            pz = (v.x * pole.X + v.y * pole.Y + v.z * pole.Z) / length;
        return (Math.Atan2(py, px) / Rad, Math.Asin(Math.Clamp(pz, -1, 1)) / Rad);
    }

    private static double Dot(AstroVector a, AstroVector b) => a.x * b.x + a.y * b.y + a.z * b.z;

    internal static double Wrap180(double deg) => ((deg + 180) % 360 + 360) % 360 - 180;
}
