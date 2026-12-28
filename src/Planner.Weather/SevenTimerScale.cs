using System.Globalization;

namespace Planner.Weather;

/// <summary>
/// The arcseconds 7Timer! documents for its seeing levels 1 to 8 (http://www.7timer.info/doc.php, the METEO table; the ASTRO
/// icons give the same ranges): under 0.5, 0.5-0.75, 0.75-1, 1-1.25, 1.25-1.5, 1.5-2, 2-2.5 and over 2.5. A level is a range, not
/// a measurement, so a mean is given as the range between the mean lower edge and the mean upper edge.
/// </summary>
public static class SevenTimerScale
{
    private static readonly double[] Lows = { 0.0, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 2.5 };
    private static readonly double?[] Highs = { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 2.5, null };

    private static string Number(double value) => value.ToString("0.0#", CultureInfo.InvariantCulture);

    /// <summary>One level as arcseconds, for example "0.75-1.0 arcsec".</summary>
    public static string Arcsec(int level) => MeanArcsec(new[] { (1.0, level) });

    /// <summary>The weighted mean of levels (hours, level) as arcseconds: "low-high arcsec", "under X" or "X arcsec or more".</summary>
    public static string MeanArcsec(IEnumerable<(double Weight, int Level)> levels)
    {
        var list = levels.ToList();
        var total = list.Sum(l => l.Weight);
        var low = list.Sum(l => l.Weight * Lows[l.Level - 1]) / total;
        if (list.All(l => Highs[l.Level - 1] is null))
            return $"over {Number(low)} arcsec";
        if (list.Any(l => Highs[l.Level - 1] is null))
            return $"{Number(low)} arcsec or more";

        var high = list.Sum(l => l.Weight * Highs[l.Level - 1]!.Value) / total;
        return low < 0.005 ? $"under {Number(high)} arcsec" : $"{Number(low)}-{Number(high)} arcsec";
    }
}
