namespace Planner.Engine;

/// <summary>
/// Moon facts for a Night. Illumination is taken at local midnight (search start plus 12 hours). AvoidanceDeg is the Night's Moon
/// avoidance angle (#250): a broadband target closer to the Moon than this is blocked while the Moon is up and lit enough; null
/// without a dark.
/// </summary>
public sealed record MoonSummary(
    double IlluminationPercent,
    string PhaseName,
    IReadOnlyList<DateTime> RiseUtc,
    IReadOnlyList<DateTime> SetUtc,
    double? AvoidanceDeg = null);

/// <summary>
/// The twilight stages on either side of the astronomical night: sunset to civil dusk (Sun at -6 degrees) to nautical dusk
/// (-12) to astronomical dusk (-18), and back after dawn. Sunset and sunrise are at -0.8333 degrees (refraction and the
/// Sun's radius).
/// </summary>
public sealed record TwilightTimes(
    DateTime SunsetUtc,
    DateTime CivilDuskUtc,
    DateTime NauticalDuskUtc,
    DateTime NauticalDawnUtc,
    DateTime CivilDawnUtc,
    DateTime SunriseUtc);

/// <summary>
/// DuskUtc and DawnUtc bound the dark the Night is planned in, the nautical dark (Sun below -12 degrees), which narrowband and
/// the Moon use whole (#243, option B). AstronomicalDuskUtc and AstronomicalDawnUtc bound the astronomical dark inside it (below
/// -18), the only part broadband uses; null when the Sun stays above -18. NarrowbandOnly: that astronomical dark is missing or
/// shorter than the smallest usable window, so broadband has no hours. DuskUtc, DawnUtc and Twilight are null when the Sun
/// never reaches -12 degrees.
/// </summary>
public sealed record NightSummary(
    Night Night,
    DateTime? DuskUtc,
    DateTime? DawnUtc,
    double LowestSunAltitudeDeg,
    MoonSummary Moon,
    TwilightTimes? Twilight = null,
    MoonTrack? MoonTrack = null,
    bool NarrowbandOnly = false,
    DateTime? AstronomicalDuskUtc = null,
    DateTime? AstronomicalDawnUtc = null)
{
    /// <summary>The dusk of the dark a pick uses: astronomical for broadband, nautical for narrowband and the Moon (#243).</summary>
    public DateTime? DuskFor(Pick pick) => NightPlanner.NeedsAstronomicalDark(pick.Target) ? AstronomicalDuskUtc ?? DuskUtc : DuskUtc;
}

/// <summary>
/// The Moon's geometric altitude (degrees) at sampled times over the 24 hours from local noon (the Night's search start), for
/// charts that show it without a target. AzimuthDeg (north through east) and HorizonDeg, the Site's horizon profile at that
/// azimuth (0 without one), say where the Moon is behind the local horizon.
/// </summary>
public sealed record MoonTrack(
    IReadOnlyList<DateTime> TimesUtc, IReadOnlyList<double> AltitudeDeg,
    IReadOnlyList<double>? AzimuthDeg = null, IReadOnlyList<double>? HorizonDeg = null);

/// <summary>Picks are ordered by Usable hours, highest first; ties are broken by catalogue identifier.</summary>
public sealed record Plan(NightSummary Night, IReadOnlyList<Pick> Picks, ConditionsReport Conditions);
