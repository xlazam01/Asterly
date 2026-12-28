using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>
/// Narrowband in the nautical dark (#243, option B): on every night narrowband, the narrowband part of a both-modes Project and the
/// Moon use the nautical dark (Sun below -12 degrees); broadband keeps the astronomical dark (below -18). A night whose astronomical
/// dark is missing or shorter than the smallest usable window is narrowband only.
/// </summary>
public class NarrowbandNightTests
{
    // Prague: 2026-06-21 has no astronomical dark, 2026-07-12 only 28 minutes, 2026-07-15 has 79 minutes (golden data).
    private static readonly Target Ngc7000Narrow = new("NGC7000", 20.9797, 44.3167, Mode: ImagingMode.Narrowband);
    private static readonly Target Ngc7000Broad = new("NGC7000", 20.9797, 44.3167, Mode: ImagingMode.Broadband);

    private static Plan PlanFor(string date, params Target[] targets)
    {
        var golden = GoldenNightSummary.CaseFor("prague", date);
        return NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), targets);
    }

    [Theory]
    [MemberData(nameof(GoldenNightSummary.Cases), MemberType = typeof(GoldenNightSummary))]
    [Trait("Requirement", "COND-008")]
    public void A_night_is_narrowband_only_exactly_when_astropy_says_so(GoldenCase golden)
    {
        var night = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden)).Night;

        Assert.Equal(golden.NarrowbandOnly, night.NarrowbandOnly);
    }

    [Theory]
    [InlineData("2026-06-21")]
    [InlineData("2026-07-12")]
    [Trait("Requirement", "COND-008")]
    public void Narrowband_still_has_the_nautical_dark_when_the_astronomical_dark_is_too_short(string date)
    {
        var pick = Assert.Single(PlanFor(date, Ngc7000Narrow).Picks);

        Assert.True(pick.UsableHours >= 1.0, $"narrowband usable {pick.UsableHours:0.00} h");
        Assert.Contains("narrowband", pick.Why);
    }

    [Theory]
    [InlineData("2026-06-21")]
    [InlineData("2026-07-12")]
    [Trait("Requirement", "COND-008")]
    public void Broadband_keeps_the_astronomical_dark_and_says_why_it_has_no_hours(string date)
    {
        var pick = Assert.Single(PlanFor(date, Ngc7000Broad).Picks);

        Assert.Empty(pick.Windows);
        Assert.Equal(0.0, pick.UsableHours);
        Assert.Equal(0.0, pick.MoonCostHours);
        Assert.Contains("no usable astronomical dark", pick.Why);
    }

    [Theory]
    [InlineData("2026-07-15")]
    [InlineData("2026-10-21")]
    [Trait("Requirement", "COND-008")]
    public void On_every_night_broadband_keeps_to_the_astronomical_dark_and_narrowband_gets_the_twilight_too(string date)
    {
        var plan = PlanFor(date, Ngc7000Narrow, Ngc7000Broad with { Id = "NGC7000B" });
        var narrow = plan.Picks.Single(p => p.Target.Id == "NGC7000");
        var broad = plan.Picks.Single(p => p.Target.Id == "NGC7000B");

        Assert.False(plan.Night.NarrowbandOnly);
        var astroDusk = plan.Night.AstronomicalDuskUtc!.Value;
        var astroDawn = plan.Night.AstronomicalDawnUtc!.Value;
        Assert.All(broad.Windows, w => Assert.True(w.StartUtc >= astroDusk && w.EndUtc <= astroDawn));
        Assert.True(narrow.UsableHours > broad.UsableHours, $"narrowband {narrow.UsableHours:0.00} h, broadband {broad.UsableHours:0.00} h");
        Assert.Contains(narrow.Windows, w => w.StartUtc < astroDusk || w.EndUtc > astroDawn);
    }

    [Fact]
    [Trait("Requirement", "COND-008")]
    [Trait("Requirement", "PICK-005")]
    public void A_twilight_stretch_under_a_minute_gets_no_segment_of_its_own()
    {
        // Golden data, prague 2026-10-21: M31 is usable to 03:47:35Z, half a minute after astronomical dawn at 03:47:05Z. That half
        // minute of twilight is not worth a filter change, so it goes with the broadband segment before it; the windows stay as they are.
        var m31 = new Target("M31", 0.712306, 41.2689, Mode: ImagingMode.Broadband);
        var both = new Project("p", m31.Id, ProjectState.Active, ImagingModeChoice.Both, FramingMode.SingleFrame,
            Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());
        var golden = GoldenNightSummary.CaseFor("prague", "2026-10-21");

        var pick = Assert.Single(NightPlanner.Plan(
            GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), new[] { m31 }, projects: new[] { both }).Picks);

        Assert.All(pick.Segments, s => Assert.True(s.EndUtc - s.StartUtc >= TimeSpan.FromMinutes(1), $"{s.Mode} {s.StartUtc:HH:mm:ss}-{s.EndUtc:HH:mm:ss}"));
        Assert.Equal(ImagingMode.Narrowband, pick.Segments[0].Mode);                   // the 37 minutes of dusk twilight stay narrowband
        Assert.Equal(ImagingMode.Broadband, pick.Segments[^1].Mode);
        Assert.Equal(pick.Windows[^1].EndUtc, pick.Segments[^1].EndUtc);
    }

    [Fact]
    [Trait("Requirement", "COND-008")]
    [Trait("Requirement", "PICK-005")]
    public void A_both_modes_project_is_narrowband_for_the_whole_of_a_narrowband_only_night()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-06-21");
        var both = new Project("p", Ngc7000Broad.Id, ProjectState.Active, ImagingModeChoice.Both, FramingMode.SingleFrame,
            Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());

        var pick = Assert.Single(NightPlanner.Plan(
            GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), new[] { Ngc7000Broad }, projects: new[] { both }).Picks);

        Assert.True(pick.UsableHours >= 1.0);
        Assert.NotEmpty(pick.Segments);
        Assert.All(pick.Segments, s => Assert.Equal(ImagingMode.Narrowband, s.Mode));
    }
}
