using Planner.Engine;

namespace Planner.Engine.Tests;

public class RankingTests
{
    private static (Site Site, Night Night) PragueWinter()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        return (GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden));
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public void Picks_are_ordered_by_usable_hours_highest_first()
    {
        var (site, night) = PragueWinter();

        var plan = NightPlanner.Plan(site, night, GoldenTargetWindows.AllTargets());

        var hours = plan.Picks.Select(p => p.UsableHours).ToList();
        Assert.Equal(hours.OrderByDescending(h => h).ToList(), hours);
        Assert.Equal(GoldenTargetWindows.AllTargets().Count, plan.Picks.Count);
        // Astropy golden ranking for this Night: NGC188 and M81 are up almost all night, NGC5139 never rises.
        Assert.Equal("NGC5139", plan.Picks[^1].Target.Id);
        Assert.Equal(0, plan.Picks[^1].UsableHours);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public void Equal_usable_hours_are_ordered_by_catalogue_identifier_whatever_the_input_order()
    {
        var (site, night) = PragueWinter();
        var m31 = GoldenTargetWindows.AllTargets().Single(t => t.Id == "M31");
        var twins = new[] { m31 with { Id = "NGC0300" }, m31 with { Id = "IC0010" }, m31 with { Id = "NGC0224" } };

        var forward = NightPlanner.Plan(site, night, twins).Picks.Select(p => p.Target.Id).ToList();
        var backward = NightPlanner.Plan(site, night, twins.Reverse().ToArray()).Picks.Select(p => p.Target.Id).ToList();

        Assert.Equal(new[] { "IC0010", "NGC0224", "NGC0300" }, forward);
        Assert.Equal(forward, backward);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public void A_forecast_that_clouds_out_part_of_the_night_leaves_urgency_unchanged()
    {
        // #238: urgency compares tonight with a later night by the astronomy alone, so tonight's cloud must not count in it.
        var (site, night) = PragueWinter();
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        var cloudFrom = golden.DuskUtc!.Value.AddHours(3);
        var hours = Enumerable.Range(0, 30)
            .Select(h => night.SearchStartUtc.AddHours(h))
            .Select(start => new HourlyConditions(start, start >= cloudFrom && start < cloudFrom.AddHours(3) ? 90 : 5, 15, 50, 2))
            .ToList();

        var clear = NightPlanner.Plan(site, night, GoldenTargetWindows.AllTargets());
        var clouded = NightPlanner.Plan(site, night, GoldenTargetWindows.AllTargets(), new ConditionsSnapshot(hours));

        var cut = clouded.Picks.Where(p => p.UsableHours < clear.Picks.Single(c => c.Target.Id == p.Target.Id).UsableHours - 0.5).ToList();
        Assert.NotEmpty(cut);
        foreach (var pick in clouded.Picks.Where(p => p.UrgencyHours is not null))
        {
            var reference = clear.Picks.Single(c => c.Target.Id == pick.Target.Id);
            Assert.Equal(reference.UrgencyHours!.Value, pick.UrgencyHours!.Value, 6);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-003")]
    [Trait("Requirement", "COND-008")]
    public void No_astronomical_night_leaves_hours_to_narrowband_only()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-06-21");

        var plan = NightPlanner.Plan(
            GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), GoldenTargetWindows.AllTargets());

        Assert.True(plan.Night.NarrowbandOnly);
        Assert.All(plan.Picks.Where(p => p.Mode == ImagingMode.Broadband), p => Assert.Equal(0.0, p.UsableHours));
        Assert.Contains(plan.Picks, p => p.Mode == ImagingMode.Narrowband && p.UsableHours > 0);
    }
}
