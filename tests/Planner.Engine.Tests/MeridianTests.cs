using Planner.Engine;

namespace Planner.Engine.Tests;

public class MeridianTests
{
    // Astropy hour-angle crossings (HADec frame): the time the target rises through hour angle zero, if that is inside
    // the Night and the target is then at or above the 30 degree minimum altitude.
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(30);

    private static Pick PickFor(string site, string localDate, Target target)
    {
        var night = GoldenNightSummary.CaseFor(site, localDate);
        return NightPlanner.Plan(GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), new[] { target }).Picks[0];
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "FRAME-006")]
    public void The_meridian_crossing_matches_astropy_golden_data(GoldenWindowCase golden)
    {
        var pick = PickFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden));

        if (golden.MeridianCrossingUtc is null)
        {
            Assert.Null(pick.MeridianCrossingUtc);
            return;
        }

        Assert.NotNull(pick.MeridianCrossingUtc);
        Assert.InRange((pick.MeridianCrossingUtc.Value - golden.MeridianCrossingUtc.Value).Duration(), TimeSpan.Zero, Tolerance);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.MoonCases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "FRAME-006")]
    public void The_moon_crosses_the_meridian_when_astropy_says_it_does(GoldenMoonCase golden)
    {
        var pick = PickFor(golden.Site, golden.LocalDate, Target.Moon);

        if (golden.MeridianCrossingUtc is null)
        {
            Assert.Null(pick.MeridianCrossingUtc);
            return;
        }

        Assert.NotNull(pick.MeridianCrossingUtc);
        Assert.InRange((pick.MeridianCrossingUtc.Value - golden.MeridianCrossingUtc.Value).Duration(), TimeSpan.Zero, Tolerance);
    }

    [Fact]
    [Trait("Requirement", "FRAME-006")]
    public void The_golden_set_has_crossings_to_check_and_cases_without_one()
    {
        // Guards the golden set itself: the tests above prove nothing if all of them are null or all are set.
        var cases = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]).ToList();

        Assert.InRange(cases.Count(c => c.MeridianCrossingUtc is not null), 20, cases.Count - 20);
        Assert.Contains(cases, c => c.MeridianCrossingUtc is null && c.AltitudeAtCrossingDeg is not null);   // crossed too low
        Assert.Contains(cases, c => c.AltitudeAtCrossingDeg is null);                                       // crossed outside the Night
    }

    [Fact]
    [Trait("Requirement", "FRAME-006")]
    public void The_crossing_is_always_inside_the_night()
    {
        var m31 = new Target("M31", 0.712306, 41.2689, Mode: ImagingMode.Narrowband);
        var first = PickFor("prague", "2026-12-21", m31);
        var night = GoldenNightSummary.CaseFor("prague", "2026-12-21");
        var summary = NightPlanner.Plan(GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night)).Night;

        Assert.NotNull(first.MeridianCrossingUtc);
        Assert.InRange(first.MeridianCrossingUtc.Value, summary.DuskUtc!.Value, summary.DawnUtc!.Value);
    }
}

