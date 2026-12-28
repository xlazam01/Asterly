using Planner.Engine;

namespace Planner.Engine.Tests;

public class FavourabilityTests
{
    [Theory]
    [InlineData(0.0, 0, 0)]
    [InlineData(6.0, 0, 10)]
    [InlineData(9.0, 0, 10)]          // capped at 6 hours
    [InlineData(3.0, 0, 5)]
    [InlineData(5.2, 0, 9)]           // 8.67 rounds to 9
    [InlineData(5.2, 2, 7)]           // 8.67 - 2 = 6.67 rounds to 7
    [InlineData(1.0, 3, 0)]           // 1.67 - 3 is below zero: stays 0
    [Trait("Requirement", "COND-004")]
    public void Weather_is_ten_times_the_clear_stretch_over_six_hours_minus_one_per_warning(double clearHours, int warnings, int expected)
    {
        Assert.Equal(expected, Favourability.Weather(clearHours, warnings));
    }

    // 7Timer! documents its levels in arcseconds: under 0.5, 0.5-0.75, 0.75-1, 1-1.25, 1.25-1.5, 1.5-2, 2-2.5, over 2.5. The score
    // reads each level at its midpoint (2.75 for "over 2.5"): 10 at 1.0 arcsec or better, falling straight to 0 at 2.75 (#102).
    [Theory]
    [InlineData(1.0, 10)]             // under 0.5
    [InlineData(3.0, 10)]             // 0.75-1: better than 1 arcsec
    [InlineData(4.0, 9)]              // 1-1.25: (2.75 - 1.125) / 1.75 x 10 = 9.29
    [InlineData(5.0, 8)]              // 1.25-1.5: 7.86, still green
    [InlineData(6.0, 6)]              // 1.5-2: 5.71, yellow
    [InlineData(7.0, 3)]              // 2-2.5: 2.86, red
    [InlineData(8.0, 0)]              // over 2.5
    [InlineData(4.5, 9)]              // between levels 4 and 5: 1.25 arcsec, 8.57
    [Trait("Requirement", "COND-006")]
    public void Seeing_is_scored_by_arcseconds_ten_at_one_arcsec_or_better_zero_from_two_and_three_quarters(double meanLevel, int expected)
    {
        Assert.Equal(expected, Favourability.Seeing(meanLevel));
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(3.0, 5)]
    [InlineData(8.5, 10)]             // capped at 6 hours, the same saturation as the Score
    [InlineData(4.0, 7)]              // 6.67 rounds to 7
    [Trait("Requirement", "COND-004")]
    public void Availability_is_ten_times_the_usable_hours_over_six_hours_capped_at_ten(double usableHours, int expected)
    {
        Assert.Equal(expected, Favourability.Availability(usableHours));
    }

    [Theory]
    [InlineData(0, SignalLevel.Red)]
    [InlineData(4, SignalLevel.Red)]
    [InlineData(5, SignalLevel.Yellow)]
    [InlineData(7, SignalLevel.Yellow)]
    [InlineData(8, SignalLevel.Green)]
    [InlineData(10, SignalLevel.Green)]
    [Trait("Requirement", "COND-004")]
    public void Scores_of_0_to_4_are_red_5_to_7_yellow_and_8_to_10_green(int score, SignalLevel expected)
    {
        Assert.Equal(expected, Favourability.Level(score));
    }
}
