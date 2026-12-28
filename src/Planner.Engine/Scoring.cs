using System.Globalization;

namespace Planner.Engine;

/// <summary>The Score weights, kept in one place (docs/v1-thresholds.md). Not user-editable in v1.</summary>
public static class ScoreRules
{
    /// <summary>The hours part is 0.9 at this many usable hours and keeps growing slowly to 1.0 at <see cref="FullHours"/>.</summary>
    public const double SaturationHours = 6.0;

    public const double FullHours = 12.0;
    public const double HoursPartAtSaturation = 0.9;

    public const double HoursWeight = 0.70;
    public const double FramingWeight = 0.30;

    /// <summary>The most a target can score on hours and framing alone.</summary>
    public const double BaseScale = 80.0;

    /// <summary>The most an Active Project with all its hours still to do can add.</summary>
    public const double ProgressBoostMax = 10.0;

    /// <summary>What a favourite target adds, whatever else it is.</summary>
    public const double FavouritePoints = 6.0;

    /// <summary>The most a recent project adds: full for activity today, falling to nothing over <see cref="RecentDays"/> days.</summary>
    public const double RecentPointsMax = 4.0;

    public const int RecentDays = 30;

    /// <summary>How many nights ahead the urgency of a target (the usable hours it is losing) is looked at.</summary>
    public const int UrgencyLookAheadDays = 30;

    /// <summary>A mosaic (a target over 100% of the short side) counts this share of the framing fit, as it needs several nights.</summary>
    public const double MosaicFramingFactor = 0.85;

    /// <summary>0 to 0.9 over the first six hours, then 0.9 to 1.0 up to twelve; nothing below zero or above one.</summary>
    public static double HoursPart(double usableHours, Thresholds? thresholds = null)
    {
        var t = thresholds ?? Thresholds.Default;
        var hours = Math.Max(0.0, usableHours);
        return hours <= t.SaturationHours
            ? HoursPartAtSaturation * hours / t.SaturationHours
            : Math.Min(1.0, HoursPartAtSaturation + (1.0 - HoursPartAtSaturation) * (hours - t.SaturationHours) / (t.FullHours - t.SaturationHours));
    }

    /// <summary>Mean altitudes within three degrees of each other count as equal when ties on Score are broken.</summary>
    public static int AltitudeBucket(double? meanAltitudeDeg) =>
        meanAltitudeDeg is { } altitude ? (int)Math.Round(altitude / 3.0, MidpointRounding.AwayFromZero) : int.MinValue;
}

/// <summary>BasePoints are the hours and framing points alone (at most the BaseScale); the meter on Pick and Today is drawn from them (#245).</summary>
public sealed record ScoreBreakdown(
    double Total, double HoursPart, double? FramingPart, double ProgressBoost, double FavouritePoints = 0.0, double RecentPoints = 0.0,
    double BasePoints = 0.0);

public static class ScoreFormula
{
    /// <param name="usableHours">Usable hours for the target's imaging mode (the Moon acts only through these).</param>
    /// <param name="framingFit">0 to 1, or null when there is no framing yet; the hours part then carries all the weight.</param>
    /// <param name="progressRemaining">Fraction (0 to 1) of an Active Project's hours still to do; 0 for everything else.</param>
    /// <param name="favourite">The owner's favourite: adds <see cref="ScoreRules.FavouritePoints"/>.</param>
    /// <param name="recent">0 to 1: how recent the target's project activity is (1 today, 0 at thirty days or more or without a project).</param>
    /// <param name="mosaic">The target is larger than the sensor: its framing part is reduced.</param>
    public static ScoreBreakdown Compute(
        double usableHours, double? framingFit, double progressRemaining, bool favourite = false, double recent = 0.0, bool mosaic = false,
        Thresholds? thresholds = null)
    {
        var t = thresholds ?? Thresholds.Default;
        var hoursPart = ScoreRules.HoursPart(usableHours, t);
        var framingPart = framingFit is { } fit
            ? Math.Clamp(fit, 0.0, 1.0) * (mosaic ? t.MosaicFramingFactor : 1.0)
            : (double?)null;

        var basePoints = framingPart is { } framing
            ? t.BaseScale * (t.HoursWeight * hoursPart + t.FramingWeight * framing)
            : t.BaseScale * hoursPart;
        var boost = t.ProgressBoostMax * Math.Clamp(progressRemaining, 0.0, 1.0);
        var favouritePoints = favourite ? t.FavouritePoints : 0.0;
        var recentPoints = t.RecentPointsMax * Math.Clamp(recent, 0.0, 1.0);

        return new ScoreBreakdown(
            Math.Clamp(basePoints + boost + favouritePoints + recentPoints, 0.0, 100.0), hoursPart, framingPart, boost, favouritePoints, recentPoints,
            basePoints);
    }
}
/// <summary>What the "why" line is built from. Optional parts appear only when given.</summary>
public sealed record WhyInputs(
    ImagingMode Mode,
    TargetKind Kind,
    double UsableHours,
    double MoonCostHours = 0.0,
    double? FramingFit = null,
    double? ProgressRemaining = null,
    bool SizeUnknown = false,
    bool Both = false,
    bool NoAstronomicalDark = false);

/// <summary>The one-line "why" for a pick, from a fixed template. Never written by AI and free of clock times.</summary>
public static class WhyText
{
    private const double MinMoonCostHoursToMention = 0.05;

    public static string For(WhyInputs why)
    {
        var text = new System.Text.StringBuilder();
        text.Append(Format(why.UsableHours)).Append(" h usable, ");

        if (why.Kind == TargetKind.Moon)
            text.Append("the Moon itself");
        else if (why.Both)
            text.Append("both modes");
        else
        {
            text.Append(why.Mode == ImagingMode.Narrowband ? "narrowband" : "broadband");
            if (why.NoAstronomicalDark)
                text.Append(" (no usable astronomical dark tonight)");
            else if (why.Mode == ImagingMode.Broadband && why.MoonCostHours >= MinMoonCostHoursToMention)
                text.Append($" (Moon costs {Format(why.MoonCostHours)} h)");
        }

        if (why.FramingFit is { } fit)
            text.Append($", framing fit {(fit * 100).ToString("0", CultureInfo.InvariantCulture)}%");
        else if (why.SizeUnknown)
            text.Append(", size unknown");
        if (why.ProgressRemaining is { } remaining)
            text.Append($", {(remaining * 100).ToString("0", CultureInfo.InvariantCulture)}% of the hours still needed");

        return text.ToString();
    }

    private static string Format(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);
}

