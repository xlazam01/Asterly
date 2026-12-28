namespace Planner.Engine;

/// <summary>Narrowband ignores the Moon; broadband loses the time the Moon blocks it (PICK-002).</summary>
public enum ImagingMode { Narrowband, Broadband }

/// <summary>Fixed objects have J2000 coordinates; the Moon moves, so it is followed from its real position.</summary>
public enum TargetKind { Fixed, Moon }

/// <summary>
/// A candidate object. Id is the catalogue identifier used for stable ordering. The mode defaults to broadband,
/// the cautious choice, so a target never escapes the Moon rule by accident.
/// </summary>
public sealed record Target(
    string Id,
    double RaHours,
    double DecDeg,
    string? Name = null,
    ImagingMode Mode = ImagingMode.Broadband,
    TargetKind Kind = TargetKind.Fixed,
    double? MajorAxisArcmin = null,
    double? MinorAxisArcmin = null,
    double? PositionAngleDeg = null,
    FilterRole NarrowbandFilter = FilterRole.DualBand)
{
    /// <summary>The Moon as an imaging target: broadband, never blocked by itself, 31.1 arcminutes across on average.</summary>
    public static Target Moon { get; } =
        new("MOON", 0, 0, "Moon", ImagingMode.Broadband, TargetKind.Moon, MajorAxisArcmin: 31.1, MinorAxisArcmin: 31.1);
}

public sealed record UsableWindow(DateTime StartUtc, DateTime EndUtc)
{
    public TimeSpan Duration => EndUtc - StartUtc;
}

/// <summary>
/// A ranked candidate. Score is 0 to 100 (ScoreFormula); Why is its templated one-line reason; MoonCostHours is the
/// usable time a broadband target loses to the Moon. NeedsFilter is the kind of filter the target needs and the Rig does not have
/// (#487), null when the Rig can image it or there is no Rig: such a target keeps its Score, but ranks after every one the Rig can image.
/// </summary>
public sealed record Pick(
    Target Target,
    ImagingMode Mode,
    IReadOnlyList<UsableWindow> Windows,
    double UsableHours,
    double Score,
    string Why,
    double MoonCostHours,
    FramingInfo? Framing,
    bool Both,
    PickProject? Project,
    IReadOnlyList<FilterSegment> Segments,
    MosaicPlan? Mosaic,
    DateTime? MeridianCrossingUtc,
    IReadOnlyList<UsableWindow> WestOfMeridian,
    ScoreBreakdown? Breakdown = null,
    SkyProfile? Sky = null,
    double? MeanAltitudeDeg = null,
    double? UrgencyHours = null,
    FramePlacement? Placement = null,
    FilterKind? NeedsFilter = null);

/// <summary>
/// What the Night looks like for one pick, thinned to about one sample every ten minutes for drawing: the target's
/// altitude, the altitude it must reach to be usable, the Moon's altitude, and when the Moon blocks the target. ClosestMoonDeg is the
/// least angle between the Moon and the target over the dark, wherever the Moon is (null for the Moon itself);
/// ClosestBlockingMoonDeg the least angle while the Moon could block it (up and lit enough), null when it never could.
/// MoonSeparationDeg is the angle to the Moon at each sample while it could block, NaN while it could not (null for the Moon).
/// </summary>
public sealed record SkyProfile(
    IReadOnlyList<DateTime> TimesUtc,
    IReadOnlyList<double> TargetAltitudeDeg,
    IReadOnlyList<double> LimitDeg,
    IReadOnlyList<double> MoonAltitudeDeg,
    IReadOnlyList<UsableWindow> MoonBlocked,
    IReadOnlyList<double> TargetAzimuthDeg,
    double? ClosestMoonDeg = null,
    double? ClosestBlockingMoonDeg = null,
    IReadOnlyList<double>? MoonSeparationDeg = null);

/// <summary>
/// When the Moon blocks a broadband target (PICK-002, docs/v1-thresholds.md, #250): the Moon is over the Site's Horizon at its own
/// azimuth (above 0 degrees without one), lit at least <see cref="MinIlluminationPercent"/>, and closer to the target than the
/// Moon avoidance angle. That angle is the Lorentzian used by ACP and NINA Target Scheduler: the full distance at full Moon, half of
/// it <see cref="AvoidanceWidthDays"/> before or after, taken once per Night at the middle of its dark.
/// </summary>
public static class MoonRules
{
    public const double MinIlluminationPercent = 15.0;
    public const double AvoidanceAtFullDeg = 60.0;
    public const double AvoidanceWidthDays = 7.0;
    public const double SynodicMonthDays = 29.530589;

    /// <summary>Days from full Moon from the geocentric Sun-Moon elongation (180 degrees at full).</summary>
    public static double DaysFromFull(double elongationDeg) => (180.0 - elongationDeg) / 360.0 * SynodicMonthDays;

    public static double AvoidanceDeg(double elongationDeg, double atFullDeg, double widthDays)
    {
        var x = DaysFromFull(elongationDeg) / widthDays;
        return atFullDeg / (1.0 + x * x);
    }

    /// <summary>The Moon avoidance angle at one instant, from the Moon's elongation then.</summary>
    public static double AvoidanceAt(DateTime utc, Thresholds limits) =>
        AvoidanceDeg(CosineKitty.Astronomy.Elongation(CosineKitty.Body.Moon, new CosineKitty.AstroTime(utc)).elongation,
            limits.MoonAvoidanceAtFullDeg, limits.MoonAvoidanceWidthDays);

    public static bool Blocks(double moonAltitudeDeg, double horizonDeg, double illuminationPercent, double separationDeg, double avoidanceDeg) =>
        moonAltitudeDeg > horizonDeg
        && illuminationPercent >= MinIlluminationPercent
        && separationDeg < avoidanceDeg;
}

