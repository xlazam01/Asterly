namespace Planner.Engine;

/// <summary>
/// Airmass as the secant of the zenith angle (plane-parallel, as Astropy's AltAz.secz). It overstates the airmass near the horizon,
/// where no target is usable anyway; null at or below the horizon, where it means nothing.
/// </summary>
public static class Airmass
{
    public static double? Of(double altitudeDeg) =>
        altitudeDeg <= 0.0 ? null : 1.0 / Math.Sin(altitudeDeg * Math.PI / 180.0);
}
