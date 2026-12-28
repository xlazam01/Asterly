using Planner.Engine;

namespace Planner.Engine.Tests;

public class AirmassTests
{
    // Astropy's AltAz.secz: 1 / cos(zenith angle) = 1 / sin(altitude).
    [Theory]
    [Trait("Requirement", "UI-002")]
    [InlineData(90.0, 1.0)]
    [InlineData(30.0, 2.0)]
    [InlineData(19.471220634490692, 3.0)]   // asin(1/3)
    public void Airmass_is_the_secant_of_the_zenith_angle(double altitudeDeg, double expected)
    {
        Assert.Equal(expected, Airmass.Of(altitudeDeg)!.Value, 9);
    }

    [Theory]
    [Trait("Requirement", "UI-002")]
    [InlineData(0.0)]
    [InlineData(-12.0)]
    public void Below_the_horizon_there_is_no_airmass(double altitudeDeg)
    {
        Assert.Null(Airmass.Of(altitudeDeg));
    }
}
