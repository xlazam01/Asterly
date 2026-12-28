using Planner.Weather;

namespace Planner.Weather.Tests;

public class SevenTimerScaleTests
{
    [Theory]
    [InlineData(1, "under 0.5 arcsec")]
    [InlineData(2, "0.5-0.75 arcsec")]
    [InlineData(3, "0.75-1.0 arcsec")]
    [InlineData(4, "1.0-1.25 arcsec")]
    [InlineData(5, "1.25-1.5 arcsec")]
    [InlineData(6, "1.5-2.0 arcsec")]
    [InlineData(7, "2.0-2.5 arcsec")]
    [InlineData(8, "over 2.5 arcsec")]
    [Trait("Requirement", "COND-006")]
    public void A_seeing_level_is_written_as_the_arcseconds_7Timer_documents_for_it(int level, string expected)
    {
        Assert.Equal(expected, SevenTimerScale.Arcsec(level));
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void A_mean_over_several_levels_is_the_range_between_the_mean_of_the_lower_and_of_the_upper_edges()
    {
        // Two hours at level 3 (0.75-1.0) and two at level 5 (1.25-1.5): lower edges average 1.0, upper edges 1.25.
        Assert.Equal("1.0-1.25 arcsec", SevenTimerScale.MeanArcsec(new[] { (2.0, 3), (2.0, 5) }));
        // 1 h at 4 (1.0-1.25), 1 h at 6 (1.5-2.0), 2 h at 3 (0.75-1.0): lower edges average 1.0, upper edges 1.3125.
        Assert.Equal("1.0-1.31 arcsec", SevenTimerScale.MeanArcsec(new[] { (1.0, 4), (1.0, 6), (2.0, 3) }));
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Edges_that_have_no_number_are_written_as_under_or_over()
    {
        Assert.Equal("under 0.5 arcsec", SevenTimerScale.MeanArcsec(new[] { (3.0, 1) }));
        Assert.Equal("over 2.5 arcsec", SevenTimerScale.MeanArcsec(new[] { (3.0, 8) }));
        // A mix with level 8 has no upper edge, so the text says how bad it is at least.
        // Level 1 starts at 0 and level 8 at 2.5: the lower edges average 1.25.
        Assert.Equal("1.25 arcsec or more", SevenTimerScale.MeanArcsec(new[] { (1.0, 1), (1.0, 8) }));
    }
}
