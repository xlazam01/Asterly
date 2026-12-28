namespace Planner.Engine;

public enum SignalLevel { Red, Yellow, Green }

/// <summary>
/// The 0 to 10 scores behind the traffic-light signals (docs/adr/0005, docs/v1-thresholds.md). Each is a whole number; 0 to 4 is
/// red, 5 to 7 yellow and 8 to 10 green. A view only draws them.
/// </summary>
public static class Favourability
{
    /// <summary>Hours of clear sky or of usable time that already count as full marks, as in the Score.</summary>
    public const double SaturationHours = 6.0;

    public const int YellowFrom = 5;
    public const int GreenFrom = 8;

    private static int Whole(double value) => Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 10);

    /// <summary>Ten times the longest clear stretch over six hours (at most ten), less one for each weather warning, not below zero.</summary>
    public static int Weather(double longestClearHours, int warnings) =>
        Whole(10.0 * Math.Min(longestClearHours, SaturationHours) / SaturationHours - warnings);

    /// <summary>The middle of each 7Timer! seeing level in arcseconds (its documented ranges; 2.75 for "over 2.5").</summary>
    private static readonly double[] SeeingMidpoints = { 0.25, 0.625, 0.875, 1.125, 1.375, 1.75, 2.25, 2.75 };

    /// <summary>Seeing this good or better scores ten; this bad or worse scores zero (arcseconds).</summary>
    public const double SeeingBestArcsec = 1.0, SeeingWorstArcsec = 2.75;

    /// <summary>
    /// From the mean 7Timer! seeing level, 1 (best) to 8 (worst), read in arcseconds (#102): the levels are not evenly spaced in
    /// arcseconds, so a level-linear score put very good seeing (1-1.25 arcsec) at a yellow 6. Ten at 1.0 arcsec or better, falling
    /// straight to zero at 2.75; a mean between two levels is read between their midpoints.
    /// </summary>
    public static int Seeing(double meanLevel)
    {
        var level = Math.Clamp(meanLevel, 1.0, 8.0);
        var below = (int)Math.Floor(level);
        var arcsec = below >= 8
            ? SeeingMidpoints[7]
            : SeeingMidpoints[below - 1] + (level - below) * (SeeingMidpoints[below] - SeeingMidpoints[below - 1]);
        return Whole(10.0 * (SeeingWorstArcsec - arcsec) / (SeeingWorstArcsec - SeeingBestArcsec));
    }

    /// <summary>Ten times the usable hours over six hours, at most ten.</summary>
    public static int Availability(double usableHours) => Whole(10.0 * Math.Min(usableHours, SaturationHours) / SaturationHours);

    /// <summary>
    /// How far the other forecast models agree with MET Norway's cloud for an hour (#237): the share of them that put it in the same
    /// cloud level. Shown beside the forecast only; it is never part of a verdict, a score or a level (COND-010).
    /// </summary>
    public static int Agreement(int agree, int count) => count <= 0 ? 0 : Whole(10.0 * agree / count);

    public static SignalLevel Level(int score) => score >= GreenFrom ? SignalLevel.Green : score >= YellowFrom ? SignalLevel.Yellow : SignalLevel.Red;
}
