using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// The ranking Score as the user sees it (#78): 0 to 10, never the engine's 0 to 100. The meter's number and level come from the base
/// score alone (hours and framing, #245), scaled to 10 against the BaseScale and rounded down, with the levels of docs/adr/0005. The
/// project and interest points are not in the colour; <see cref="Extra"/> gives them as a separate mark. The Score and the order are
/// the engine's and do not change.
/// </summary>
public static class ScoreSignal
{
    public static TrafficScore For(Pick pick, Thresholds? limits = null)
    {
        if (pick.Breakdown is not { } breakdown)
        {
            var whole = (int)Math.Clamp(Math.Floor(pick.Score / 10.0), 0, 10);
            return new TrafficScore("Score", whole, Favourability.Level(whole), $"Score {Tenths(pick.Score)} of 10");
        }

        var scale = (limits ?? Thresholds.Default).BaseScale;
        var tenths = 10.0 * breakdown.BasePoints / scale;
        var value = (int)Math.Clamp(Math.Floor(tenths + 1e-9), 0, 10);
        var extra = Extra(pick) is { } plus ? $", project and favourite {plus}" : "";
        return new TrafficScore("Score", value, Favourability.Level(value),
            $"Hours and framing {(Math.Round(tenths * 10, MidpointRounding.AwayFromZero) / 10).ToString("0.0", CultureInfo.InvariantCulture)} of 10{extra}; score {Tenths(pick.Score)} of 10");
    }

    /// <summary>What the project boost and the favourite and recent points add, in tenths ("+0.8"); null when it is under 0.1.</summary>
    public static string? Extra(Pick pick)
    {
        if (pick.Breakdown is not { } breakdown)
            return null;

        var points = pick.Score - breakdown.BasePoints;
        return Math.Round(points, MidpointRounding.AwayFromZero) < 1.0 ? null : "+" + Tenths(points);
    }

    /// <summary>Score points (0 to 100) as tenths on the 0 to 10 scale, with one decimal: 77.5 is "7.8".</summary>
    public static string Tenths(double points) =>
        (Math.Round(points, MidpointRounding.AwayFromZero) / 10.0).ToString("0.0", CultureInfo.InvariantCulture);
}
