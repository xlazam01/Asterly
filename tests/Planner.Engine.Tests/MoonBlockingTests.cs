using Planner.Engine;

namespace Planner.Engine.Tests;

public class MoonBlockingTests
{
    // Moon thresholds are time-sampled once a minute at both ends; golden data is built on a grid of its own.
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(90);

    private static void AssertWindows(GoldenWindow[] expected, IReadOnlyList<UsableWindow> actual)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.InRange((actual[i].StartUtc - expected[i].StartUtc).Duration(), TimeSpan.Zero, Tolerance);
            Assert.InRange((actual[i].EndUtc - expected[i].EndUtc).Duration(), TimeSpan.Zero, Tolerance);
        }
    }

    private static Plan PlanFor(string site, string localDate, params Target[] targets)
    {
        var night = GoldenNightSummary.CaseFor(site, localDate);
        return NightPlanner.Plan(GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), targets);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "COND-002")]
    public void The_moons_closest_approach_to_the_target_over_the_dark_matches_astropy_golden_data(GoldenWindowCase golden)
    {
        var pick = Assert.Single(PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden)).Picks);

        // Both sides take the topocentric Moon once a minute; the engine leaves out the target's aberration (20 arcsec at most).
        Assert.NotNull(pick.Sky?.ClosestMoonDeg);
        Assert.InRange(pick.Sky!.ClosestMoonDeg!.Value, golden.ClosestMoonDeg - 0.05, golden.ClosestMoonDeg + 0.05);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public void The_moon_as_a_target_has_no_closest_approach_to_itself()
    {
        var golden = (GoldenMoonCase)((IEnumerable<object[]>)GoldenTargetWindows.MoonCases()).First()[0];

        var pick = Assert.Single(PlanFor(golden.Site, golden.LocalDate, Target.Moon).Picks);

        Assert.Null(pick.Sky?.ClosestMoonDeg);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-002")]
    public void Broadband_windows_lose_the_time_the_moon_blocks_them_as_in_astropy_golden_data(GoldenWindowCase golden)
    {
        var plan = PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden, ImagingMode.Broadband));

        var pick = Assert.Single(plan.Picks);
        Assert.Equal(ImagingMode.Broadband, pick.Mode);
        AssertWindows(golden.BroadbandWindows, pick.Windows);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-002")]
    public void Narrowband_windows_ignore_the_moon_and_are_never_shorter_than_broadband(GoldenWindowCase golden)
    {
        var narrow = PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden, ImagingMode.Narrowband));
        var broad = PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden, ImagingMode.Broadband));

        AssertWindows(golden.Windows, narrow.Picks[0].Windows);
        Assert.True(narrow.Picks[0].UsableHours >= broad.Picks[0].UsableHours - 1e-9);
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public void The_moon_really_does_cost_some_targets_hours()
    {
        // Guards the golden set itself: at least one case must differ, or the tests above prove nothing.
        var cases = (IEnumerable<object[]>)GoldenTargetWindows.Cases();
        var differing = cases.Select(c => (GoldenWindowCase)c[0])
            .Count(c => !c.Windows.Select(w => (w.StartUtc, w.EndUtc)).SequenceEqual(c.BroadbandWindows.Select(w => (w.StartUtc, w.EndUtc))));

        Assert.True(differing >= 5, $"only {differing} golden cases are affected by the Moon");
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.MoonCases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-002")]
    public void The_moon_as_a_target_is_never_blocked_by_itself(GoldenMoonCase golden)
    {
        var plan = PlanFor(golden.Site, golden.LocalDate, Target.Moon);

        var pick = Assert.Single(plan.Picks);
        Assert.Equal(ImagingMode.Broadband, pick.Mode);
        AssertWindows(golden.Windows, pick.Windows);
    }

    [Theory]
    [InlineData(10.0, 0.0, 15.0, 59.9, 60.0, true)]    // exactly 15% lit blocks
    [InlineData(10.0, 0.0, 14.9, 59.9, 60.0, false)]
    [InlineData(10.0, 0.0, 15.0, 60.0, 60.0, false)]   // exactly the avoidance angle away does not
    [InlineData(10.0, 0.0, 80.0, 30.0, 60.0, true)]
    [InlineData(0.0, 0.0, 80.0, 30.0, 60.0, false)]    // on the horizon is not above it
    [InlineData(-5.0, 0.0, 80.0, 30.0, 60.0, false)]
    [InlineData(0.1, 0.0, 80.0, 30.0, 60.0, true)]
    [InlineData(15.0, 20.0, 80.0, 30.0, 60.0, false)]  // behind the Horizon at its azimuth (#250)
    [InlineData(20.1, 20.0, 80.0, 30.0, 60.0, true)]   // just over it
    [InlineData(10.0, 0.0, 80.0, 30.0, 25.0, false)]   // a smaller avoidance angle lets the target through
    [Trait("Requirement", "PICK-002")]
    public void The_moon_blocks_a_broadband_target_when_over_the_horizon_bright_and_closer_than_the_avoidance_angle(
        double moonAltitudeDeg, double horizonDeg, double illuminationPercent, double separationDeg, double avoidanceDeg, bool blocks)
    {
        Assert.Equal(blocks, MoonRules.Blocks(moonAltitudeDeg, horizonDeg, illuminationPercent, separationDeg, avoidanceDeg));
    }

    [Theory]
    [InlineData(180.0, 60.0)]                    // full Moon: the whole distance
    [InlineData(180.0 - 7 * 360.0 / 29.530589, 30.0)]  // the width (7 days) from full: half of it
    [InlineData(90.0, 60.0 / (1 + 7.38264725 / 7 * (7.38264725 / 7)))]   // quarter: 7.38 days from full
    [InlineData(0.0, 60.0 / (1 + 14.7652945 / 7 * (14.7652945 / 7)))]  // new Moon
    [Trait("Requirement", "PICK-002")]
    public void The_moon_avoidance_angle_is_the_Lorentzian_of_the_days_from_full_moon(double elongationDeg, double expectedDeg)
    {
        Assert.Equal(expectedDeg, MoonRules.AvoidanceDeg(elongationDeg, MoonRules.AvoidanceAtFullDeg, MoonRules.AvoidanceWidthDays), 2);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-002")]
    public void The_nights_moon_avoidance_angle_matches_astropy_golden_data(GoldenWindowCase golden)
    {
        var plan = PlanFor(golden.Site, golden.LocalDate);

        // Astropy's geocentric Sun-Moon separation against the engine's elongation, a few arcseconds apart at most.
        Assert.NotNull(plan.Night.Moon.AvoidanceDeg);
        Assert.InRange(plan.Night.Moon.AvoidanceDeg!.Value, golden.MoonAvoidanceDeg - 0.01, golden.MoonAvoidanceDeg + 0.01);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-002")]
    public void With_a_horizon_the_moon_blocks_broadband_only_while_over_it_as_in_astropy_golden_data(GoldenWindowCase golden)
    {
        var nightCase = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var horizon = GoldenTargetWindows.Horizon();
        if (DateOnly.Parse(golden.LocalDate) < horizon.EffectiveFrom)
            return;

        var site = GoldenNightSummary.SiteFor(nightCase) with { Horizons = new[] { horizon } };
        var plan = NightPlanner.Plan(
            site, GoldenNightSummary.NightFor(nightCase), new[] { GoldenTargetWindows.TargetFor(golden, ImagingMode.Broadband) });

        AssertWindows(golden.BroadbandHorizonWindows, Assert.Single(plan.Picks).Windows);
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public void The_horizon_really_does_hide_the_moon_in_some_golden_cases()
    {
        // Guards the golden set: in some cases the Moon is up, lit and close but behind the Horizon for a while, or the test above
        // cannot tell the Horizon rule from the flat 0 degrees.
        var horizon = GoldenTargetWindows.Horizon();
        var hidden = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0])
            .Count(c => DateOnly.Parse(c.LocalDate) >= horizon.EffectiveFrom && c.HorizonHidesMoonMinutes > 0);

        Assert.True(hidden >= 3, $"only {hidden} golden cases where the Horizon hides a blocking Moon");
    }
}

