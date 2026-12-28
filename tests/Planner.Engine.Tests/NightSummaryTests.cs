using Planner.Engine;

namespace Planner.Engine.Tests;

public class NightSummaryTests
{
    private static readonly TimeSpan TimeTolerance = TimeSpan.FromMinutes(1);

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "COND-001")]
    public void Dusk_and_dawn_match_astropy_golden_data(GoldenCase golden)
    {
        var plan = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden));

        AssertWithin(golden.DuskUtc, plan.Night.DuskUtc);
        AssertWithin(golden.DawnUtc, plan.Night.DawnUtc);
        AssertWithin(golden.AstronomicalDuskUtc, plan.Night.AstronomicalDuskUtc);
        AssertWithin(golden.AstronomicalDawnUtc, plan.Night.AstronomicalDawnUtc);
    }

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "UI-002")]
    public void Twilight_times_match_astropy_golden_data(GoldenCase golden)
    {
        var twilight = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden)).Night.Twilight;

        if (golden.DuskUtc is null)
        {
            Assert.Null(twilight);   // no astronomical night, no twilight stages around one
            return;
        }

        Assert.NotNull(twilight);
        AssertWithin(golden.SunsetUtc, twilight.SunsetUtc);
        AssertWithin(golden.CivilDuskUtc, twilight.CivilDuskUtc);
        AssertWithin(golden.NauticalDuskUtc, twilight.NauticalDuskUtc);
        AssertWithin(golden.NauticalDawnUtc, twilight.NauticalDawnUtc);
        AssertWithin(golden.CivilDawnUtc, twilight.CivilDawnUtc);
        AssertWithin(golden.SunriseUtc, twilight.SunriseUtc);
    }

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "UI-002")]
    public void The_twilight_stages_follow_one_another_around_the_astronomical_night(GoldenCase golden)
    {
        var night = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden)).Night;
        if (night.Twilight is not { } t)
            return;

        Assert.True(t.SunsetUtc < t.CivilDuskUtc && t.CivilDuskUtc < t.NauticalDuskUtc);
        Assert.True(t.NauticalDawnUtc < t.CivilDawnUtc && t.CivilDawnUtc < t.SunriseUtc);
        // The night is the nautical dark (#243); the astronomical dark, when there is one, lies inside it.
        Assert.Equal(t.NauticalDuskUtc, night.DuskUtc);
        Assert.Equal(t.NauticalDawnUtc, night.DawnUtc);
        if (night is { AstronomicalDuskUtc: { } astroDusk, AstronomicalDawnUtc: { } astroDawn })
            Assert.True(night.DuskUtc < astroDusk && astroDusk < astroDawn && astroDawn < night.DawnUtc);
    }

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "ENG-001")]
    public void The_same_inputs_give_the_same_plan(GoldenCase golden)
    {
        var site = GoldenNightSummary.SiteFor(golden);
        var night = GoldenNightSummary.NightFor(golden);

        var first = NightPlanner.Plan(site, night);
        var second = NightPlanner.Plan(site, night);

        Assert.Equal(first.Night.DuskUtc, second.Night.DuskUtc);
        Assert.Equal(first.Night.DawnUtc, second.Night.DawnUtc);
        Assert.Equal(first.Night.LowestSunAltitudeDeg, second.Night.LowestSunAltitudeDeg);
        Assert.Equal(first.Night.Moon.IlluminationPercent, second.Night.Moon.IlluminationPercent);
        Assert.Equal(first.Night.Moon.RiseUtc, second.Night.Moon.RiseUtc);
        Assert.Equal(first.Night.Moon.SetUtc, second.Night.Moon.SetUtc);
    }

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "COND-001")]
    [Trait("Requirement", "ENG-003")]
    public void Lowest_sun_altitude_matches_astropy_golden_data(GoldenCase golden)
    {
        var plan = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden));

        Assert.InRange(plan.Night.LowestSunAltitudeDeg, golden.MinSunAltitudeDeg - 0.1, golden.MinSunAltitudeDeg + 0.1);
    }

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "COND-002")]
    public void Moon_illumination_matches_astropy_golden_data(GoldenCase golden)
    {
        var plan = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden));

        Assert.InRange(
            plan.Night.Moon.IlluminationPercent,
            golden.MoonIlluminationPercentAtLocalMidnight - 1.0,
            golden.MoonIlluminationPercentAtLocalMidnight + 1.0);
    }

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "COND-002")]
    public void Moon_rise_and_set_match_astropy_golden_data(GoldenCase golden)
    {
        var plan = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden));

        AssertAllWithin(golden.MoonRiseUtc, plan.Night.Moon.RiseUtc);
        AssertAllWithin(golden.MoonSetUtc, plan.Night.Moon.SetUtc);
    }

    [Theory]
    [InlineData(0.0, "New Moon")]
    [InlineData(90.0, "First Quarter")]
    [InlineData(180.0, "Full Moon")]
    [InlineData(270.0, "Last Quarter")]
    [InlineData(45.0, "Waxing Crescent")]
    [InlineData(135.0, "Waxing Gibbous")]
    [InlineData(225.0, "Waning Gibbous")]
    [InlineData(315.0, "Waning Crescent")]
    [InlineData(359.0, "New Moon")]
    [Trait("Requirement", "COND-002")]
    public void Moon_phase_angle_is_named(double angleDeg, string expected)
    {
        Assert.Equal(expected, MoonPhaseName.For(angleDeg));
    }

    private static void AssertAllWithin(DateTime[] expected, IReadOnlyList<DateTime> actual)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
            AssertWithin(expected[i], actual[i]);
    }

    private static void AssertWithin(DateTime? expected, DateTime? actual)
    {
        if (expected is null)
        {
            Assert.Null(actual);
            return;
        }

        Assert.NotNull(actual);
        Assert.InRange((actual.Value - expected.Value).Duration(), TimeSpan.Zero, TimeTolerance);
    }
}

