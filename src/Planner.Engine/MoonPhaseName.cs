namespace Planner.Engine;

public static class MoonPhaseName
{
    private static readonly string[] Names =
    {
        "New Moon", "Waxing Crescent", "First Quarter", "Waxing Gibbous",
        "Full Moon", "Waning Gibbous", "Last Quarter", "Waning Crescent",
    };

    /// <summary>Names the Moon phase for a Sun-Moon ecliptic longitude difference in degrees (0 new, 180 full).</summary>
    public static string For(double angleDeg)
    {
        var normalised = ((angleDeg % 360.0) + 360.0) % 360.0;
        return Names[(int)Math.Floor((normalised + 22.5) / 45.0) % 8];
    }
}
