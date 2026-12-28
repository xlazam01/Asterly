using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>Dark time left in the status bar (#142), checked against the Astropy dusk and dawn of the golden nights.</summary>
public class DarkTimeTests
{
    private static readonly TimeSpan TimeTolerance = TimeSpan.FromMinutes(1);

    private static (NightSummary Night, GoldenCase Golden) Planned(string site, string localDate)
    {
        var golden = GoldenNightSummary.CaseFor(site, localDate);
        return (NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden)).Night, golden);
    }

    private static void AssertWithin(TimeSpan expected, TimeSpan actual) =>
        Assert.True((expected - actual).Duration() <= TimeTolerance, $"expected {expected}, got {actual}");

    [Theory]
    [InlineData("prague", "2026-10-21")]
    [InlineData("tenerife", "2026-06-21")]
    [InlineData("sydney", "2026-12-21")]
    [Trait("Requirement", "COND-007")]
    public void Before_dusk_it_says_when_the_dark_starts(string site, string localDate)
    {
        var (night, golden) = Planned(site, localDate);
        var now = golden.DuskUtc!.Value.AddHours(-2);

        var dark = DarkTime.At(night, now);

        Assert.Equal(DarkPhase.Before, dark.Phase);
        Assert.Equal(night.DuskUtc, dark.StartsUtc);
        AssertWithin(golden.DawnUtc!.Value - golden.DuskUtc!.Value, dark.Left);
        Assert.Equal(1.0, dark.FractionLeft);
        Assert.Equal(Source.Computed, dark.Source);
    }

    [Theory]
    [InlineData("prague", "2026-10-21")]
    [InlineData("tenerife", "2026-06-21")]
    [InlineData("sydney", "2026-12-21")]
    [Trait("Requirement", "COND-007")]
    public void In_the_dark_it_counts_down_to_dawn(string site, string localDate)
    {
        var (night, golden) = Planned(site, localDate);
        var now = golden.DuskUtc!.Value.AddHours(3);

        var dark = DarkTime.At(night, now);

        Assert.Equal(DarkPhase.During, dark.Phase);
        Assert.Equal(night.DawnUtc, dark.EndsUtc);
        AssertWithin(golden.DawnUtc!.Value - now, dark.Left);
        var total = (golden.DawnUtc!.Value - golden.DuskUtc!.Value).TotalHours;
        Assert.InRange(dark.FractionLeft, (total - 3) / total - 0.01, (total - 3) / total + 0.01);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void After_dawn_no_dark_is_left()
    {
        var (night, golden) = Planned("prague", "2026-10-21");

        var dark = DarkTime.At(night, golden.DawnUtc!.Value.AddMinutes(5));

        Assert.Equal(DarkPhase.Over, dark.Phase);
        Assert.Equal(TimeSpan.Zero, dark.Left);
        Assert.Equal(0.0, dark.FractionLeft);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void A_night_without_any_dark_says_so()
    {
        var (planned, _) = Planned("prague", "2026-06-21");
        // The Sun stays above -12 degrees, so there is no dark at all (at 50 N in June it has the nautical dark, #243).
        var night = planned with { DuskUtc = null, DawnUtc = null };

        var dark = DarkTime.At(night, night.Night.SearchStartUtc.AddHours(10));

        Assert.Equal(DarkPhase.None, dark.Phase);
        Assert.Null(dark.StartsUtc);
        Assert.Null(dark.EndsUtc);
        Assert.Equal(TimeSpan.Zero, dark.Left);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void The_dark_left_ends_at_dawn_whole_minutes_down()
    {
        var (night, _) = Planned("prague", "2026-10-21");
        var now = night.DawnUtc!.Value.AddSeconds(-90);

        Assert.Equal(TimeSpan.FromMinutes(1), DarkTime.At(night, now).Left);
    }
}
