using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// How far a target stays from the Moon (#113), as a 0 to 10 signal against the broadband limit (docs/adr/0005): under the limit
/// red (0 to 4), up to half as far again yellow (5 to 7), beyond that green (8 to 10). The angle is the least one while the Moon
/// could block the target; when it never could (down or too dim), or the target is narrowband only, the signal has no level,
/// since the distance does not matter.
/// </summary>
public static class MoonDistance
{
    public static TrafficScore? For(Pick pick, Thresholds limits, double? avoidanceDeg = null)
    {
        if (pick.Target.Kind == TargetKind.Moon || pick.Sky?.ClosestMoonDeg is not { } anywhere)
            return null;

        var number = CultureInfo.InvariantCulture;
        // The Night's Moon avoidance angle (#250); without one, the angle at full Moon.
        var limit = avoidanceDeg ?? limits.MoonAvoidanceAtFullDeg;
        if (pick.Sky.ClosestBlockingMoonDeg is not { } closest)
            return new TrafficScore($"☾ {Math.Floor(anywhere).ToString("0", number)}°", null, null,
                $"The Moon is down or under {limits.MoonMinIlluminationPercent.ToString("0", number)}% lit whenever it could block this target");

        if (pick.Mode == ImagingMode.Narrowband && !pick.Both)
            return new TrafficScore($"☾ {Math.Floor(closest).ToString("0", number)}°", null, null,
                $"The Moon comes within {Math.Floor(closest).ToString("0", number)}°; it does not block narrowband");

        var score = Score(closest, limit);
        return new TrafficScore($"☾ {Math.Floor(closest).ToString("0", number)}°", score, Favourability.Level(score),
            $"The Moon comes within {Math.Floor(closest).ToString("0", number)}° while up and lit; broadband needs {limit.ToString("0", number)}° or more");
    }

    /// <summary>
    /// The distance through the night as a strip on the same axis as the availability strip: one cell per stretch while the Moon
    /// could block the target, in the level of its distance; no cell while it could not. Null without any such stretch.
    /// </summary>
    public static AvailabilityStrip? Strip(Pick pick, Thresholds limits, double? avoidanceDeg = null)
    {
        if (pick.Sky is not { MoonSeparationDeg: { } separation, TimesUtc: { Count: > 1 } times } || (pick.Mode == ImagingMode.Narrowband && !pick.Both))
            return null;

        var span = (times[^1] - times[0]).TotalSeconds;
        double X(int i) => (times[i] - times[0]).TotalSeconds / span;
        var cells = new List<AvailabilityCell>();
        for (var i = 0; i + 1 < times.Count; i++)
        {
            if (double.IsNaN(separation[i]) || double.IsNaN(separation[i + 1]))
                continue;

            var score = Score((separation[i] + separation[i + 1]) / 2, avoidanceDeg ?? limits.MoonAvoidanceAtFullDeg);
            cells.Add(new AvailabilityCell(X(i), X(i + 1), Favourability.Level(score)));
        }

        return cells.Count == 0 ? null : new AvailabilityStrip("", "", cells);
    }

    /// <summary>0 to 4 below the limit, 5 to 7 from the limit to one and a half times it, 8 to 10 from there to 180°.</summary>
    public static int Score(double separationDeg, double limitDeg)
    {
        var far = limitDeg * 1.5;
        var score = separationDeg < limitDeg ? 4.0 * separationDeg / limitDeg
            : separationDeg < far ? 5.0 + 2.0 * (separationDeg - limitDeg) / (far - limitDeg)
            : 8.0 + 2.0 * Math.Min(1.0, (separationDeg - far) / Math.Max(1.0, 180.0 - far));
        return (int)Math.Clamp(Math.Floor(score), 0, 10);
    }
}
