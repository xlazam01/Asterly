using CosineKitty;

namespace Planner.Engine;

public enum MoonQuarter { New, FirstQuarter, Full, LastQuarter }

public sealed record MoonPhaseTime(MoonQuarter Quarter, DateTime Utc);

/// <summary>The Moon's least (perigee) or greatest (apogee) distance from the Earth's centre.</summary>
public sealed record MoonApsis(bool Perigee, DateTime Utc, double DistanceKm);

/// <summary>
/// The Moon's place in its month at an instant (#205, #206), geocentric, so the same from every Site: the time since the last new
/// Moon and the length of this lunation, the next four phases, the distance from the Earth's centre and the apparent diameter
/// from there, and the next perigee and apogee.
/// </summary>
public sealed record MoonFacts(
    DateTime Utc,
    DateTime LastNewUtc,
    DateTime NextNewUtc,
    IReadOnlyList<MoonPhaseTime> NextPhases,
    double DistanceKm,
    double DiameterDeg,
    MoonApsis NextPerigee,
    MoonApsis NextApogee)
{
    public double AgeDays => (Utc - LastNewUtc).TotalDays;

    public double LunationDays => (NextNewUtc - LastNewUtc).TotalDays;
}

/// <summary>
/// One night of the weeks ahead on Sky and Moon (#200, #202): its astronomical night (null when there is none), the stretches of it
/// the Moon cannot spoil (down, or lit less than the blocking illumination), and the Moon's lit share and side at local midnight.
/// </summary>
public sealed record MoonNight(
    DateOnly LocalDate,
    DateTime? DuskUtc,
    DateTime? DawnUtc,
    IReadOnlyList<UsableWindow> MoonFree,
    double IlluminationPercent,
    bool Waning)
{
    public double DarkHours => DuskUtc is { } dusk && DawnUtc is { } dawn ? (dawn - dusk).TotalHours : 0.0;

    public double MoonFreeHours => MoonFree.Sum(w => (w.EndUtc - w.StartUtc).TotalHours);
}

/// <summary>The lunar month for Sky and Moon: the phases, the age and the distance (checked against Astropy), and the nights ahead.</summary>
public static class MoonMonth
{
    /// <summary>The mean distance of the Moon, which the apparent size is compared with.</summary>
    public const double MeanDistanceKm = 384_400.0;

    private const double MoonRadiusKm = 1737.4;
    private const double SynodicDays = 29.530589;
    private const double AstronomicalTwilightDeg = -18.0;

    public static MoonFacts At(DateTime utc)
    {
        var time = new AstroTime(utc);
        // The last new Moon is about phase / 360 lunations back; a three-day search around that finds it.
        var back = Astronomy.MoonPhase(time) / 360.0 * SynodicDays;
        var lastNew = Astronomy.SearchMoonPhase(0.0, time.AddDays(-back - 1.5), 3.0)
            ?? throw new InvalidOperationException("No new Moon found before " + utc.ToString("O"));

        var phases = new List<MoonPhaseTime>();
        var quarter = Astronomy.SearchMoonQuarter(time);
        for (var i = 0; i < 4; i++, quarter = Astronomy.NextMoonQuarter(quarter))
            phases.Add(new MoonPhaseTime((MoonQuarter)quarter.quarter, quarter.time.ToUtcDateTime()));
        var nextNew = phases.First(p => p.Quarter == MoonQuarter.New).Utc;

        // Libration's own distance is a short series (tens of km off); the Moon's geocentric vector is checked to a few km.
        var distanceKm = Astronomy.GeoMoon(time).Length() * Astronomy.KM_PER_AU;
        var apsis = Astronomy.SearchLunarApsis(time);
        var following = Astronomy.NextLunarApsis(apsis);
        MoonApsis Of(ApsisInfo a) => new(a.kind == ApsisKind.Pericenter, a.time.ToUtcDateTime(), a.dist_km);

        return new MoonFacts(
            utc, lastNew.ToUtcDateTime(), nextNew, phases, distanceKm, 2.0 * Math.Asin(MoonRadiusKm / distanceKm) * 180.0 / Math.PI,
            Of(apsis.kind == ApsisKind.Pericenter ? apsis : following),
            Of(apsis.kind == ApsisKind.Apocenter ? apsis : following));
    }

    /// <summary>
    /// The given nights with their Moon-free stretches, sampled every five minutes as on the Season panel, by the same rule as a
    /// plan's Moon-free hours.
    /// </summary>
    public static IReadOnlyList<MoonNight> Nights(Site site, IReadOnlyList<Night> nights, Thresholds? thresholds = null)
    {
        var rules = thresholds ?? Thresholds.Default;
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        return nights.Select(night =>
        {
            var midnight = new AstroTime(night.SearchStartUtc).AddDays(0.5);
            var lit = Astronomy.Illumination(Body.Moon, midnight).phase_fraction * 100.0;
            var waning = Astronomy.MoonPhase(midnight) > 180.0;
            var dusk = Astronomy.SearchAltitude(Body.Sun, observer, Direction.Set, new AstroTime(night.SearchStartUtc), 1.0, AstronomicalTwilightDeg);
            var dawn = dusk is null ? null : NightPlanner.DawnAfter(observer, dusk);
            if (dusk is null || dawn is null)
                return new MoonNight(night.LocalDate, null, null, Array.Empty<UsableWindow>(), lit, waning);

            var sky = new NightSky(site, dusk.ToUtcDateTime(), dawn.ToUtcDateTime(), SeasonPlanner.Step, site.HorizonFor(night.LocalDate));
            return new MoonNight(night.LocalDate, dusk.ToUtcDateTime(), dawn.ToUtcDateTime(), sky.MoonFreeRuns(rules), lit, waning);
        }).ToList();
    }
}
