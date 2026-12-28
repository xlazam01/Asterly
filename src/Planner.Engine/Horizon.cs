namespace Planner.Engine;

public sealed record HorizonPoint(double AzimuthDeg, double AltitudeDeg);

/// <summary>
/// The obstruction profile of a Site from a date onward. Azimuth is measured from north through east; the profile is
/// interpolated linearly between points and wraps around at 360 degrees. When one applies on a Night it replaces the
/// Site's flat minimum altitude, raised to the floor where it dips below it (<see cref="UsableLimit"/>).
/// </summary>
public sealed record Horizon(DateOnly EffectiveFrom, IReadOnlyList<HorizonPoint> Points)
{
    private readonly HorizonPoint[] _sorted = Points.OrderBy(p => p.AzimuthDeg).ToArray();

    public double AltitudeAt(double azimuthDeg)
    {
        var points = _sorted;
        if (points.Length == 0)
            throw new InvalidOperationException("A horizon needs at least one point.");
        if (points.Length == 1)
            return points[0].AltitudeDeg;

        var az = ((azimuthDeg % 360.0) + 360.0) % 360.0;
        var upper = Array.FindIndex(points, p => p.AzimuthDeg > az);

        HorizonPoint before, after;
        double beforeAz, afterAz;
        if (upper < 0) // past the last point: wrap to the first
        {
            before = points[^1];
            after = points[0];
            beforeAz = before.AzimuthDeg;
            afterAz = after.AzimuthDeg + 360.0;
        }
        else if (upper == 0) // before the first point: wrap from the last
        {
            before = points[^1];
            after = points[0];
            beforeAz = before.AzimuthDeg - 360.0;
            afterAz = after.AzimuthDeg;
        }
        else
        {
            before = points[upper - 1];
            after = points[upper];
            beforeAz = before.AzimuthDeg;
            afterAz = after.AzimuthDeg;
        }

        var fraction = (az - beforeAz) / (afterAz - beforeAz);
        return before.AltitudeDeg + (after.AltitudeDeg - before.AltitudeDeg) * fraction;
    }
}
