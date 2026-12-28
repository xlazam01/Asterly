using Planner.Engine;

namespace Planner.Engine.Tests;

public class UsableWindowTests
{
    private static readonly TimeSpan TimeTolerance = TimeSpan.FromMinutes(1);

    private static (Plan Plan, GoldenCase Night) PlanFor(GoldenWindowCase golden)
    {
        var nightCase = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var plan = NightPlanner.Plan(
            GoldenNightSummary.SiteFor(nightCase),
            GoldenNightSummary.NightFor(nightCase),
            new[] { GoldenTargetWindows.TargetFor(golden) });
        return (plan, nightCase);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-003")]
    [Trait("Requirement", "PICK-006")]
    public void Usable_windows_match_astropy_golden_data(GoldenWindowCase golden)
    {
        var (plan, _) = PlanFor(golden);

        var pick = Assert.Single(plan.Picks);
        Assert.Equal(golden.Windows.Length, pick.Windows.Count);
        for (var i = 0; i < golden.Windows.Length; i++)
        {
            Assert.InRange((pick.Windows[i].StartUtc - golden.Windows[i].StartUtc).Duration(), TimeSpan.Zero, TimeTolerance);
            Assert.InRange((pick.Windows[i].EndUtc - golden.Windows[i].EndUtc).Duration(), TimeSpan.Zero, TimeTolerance);
        }
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-006")]
    public void From_its_date_a_dated_horizon_raised_to_the_floor_replaces_the_flat_minimum_altitude(GoldenWindowCase golden)
    {
        Assert.Equal(Thresholds.Default.HorizonFloorDeg, GoldenTargetWindows.Floor());
        var nightCase = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var horizon = GoldenTargetWindows.Horizon();
        var site = GoldenNightSummary.SiteFor(nightCase) with { Horizons = new[] { horizon } };

        var plan = NightPlanner.Plan(
            site, GoldenNightSummary.NightFor(nightCase), new[] { GoldenTargetWindows.TargetFor(golden) });

        var expected = DateOnly.Parse(golden.LocalDate) >= horizon.EffectiveFrom ? golden.HorizonWindows : golden.Windows;
        var pick = Assert.Single(plan.Picks);
        Assert.Equal(expected.Length, pick.Windows.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.InRange((pick.Windows[i].StartUtc - expected[i].StartUtc).Duration(), TimeSpan.Zero, TimeTolerance);
            Assert.InRange((pick.Windows[i].EndUtc - expected[i].EndUtc).Duration(), TimeSpan.Zero, TimeTolerance);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-003")]
    public void Cloudy_or_rainy_forecast_hours_leave_the_usable_windows_and_so_do_hours_the_forecast_misses()
    {
        // A golden case (Astropy windows) with one window of five hours or more; two whole hours in its middle are forecast cloudy (#77).
        var golden = GoldenTargetWindows.Cases().Select(c => (GoldenWindowCase)c[0])
            .First(c => c.Windows.Length == 1 && c.Windows[0].EndUtc - c.Windows[0].StartUtc >= TimeSpan.FromHours(5));
        var nightCase = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var window = golden.Windows[0];
        var cloudFrom = new DateTime(window.StartUtc.Year, window.StartUtc.Month, window.StartUtc.Day, window.StartUtc.Hour, 0, 0, DateTimeKind.Utc).AddHours(2);
        var cloudTo = cloudFrom.AddHours(2);
        HourlyConditions Hour(DateTime start) =>
            new(start, start >= cloudFrom && start < cloudTo ? 90 : 5, 15, 50, 2, start == cloudFrom ? 0 : 0.0);

        Plan PlanWith(ConditionsSnapshot snapshot) => NightPlanner.Plan(
            GoldenNightSummary.SiteFor(nightCase), GoldenNightSummary.NightFor(nightCase), new[] { GoldenTargetWindows.TargetFor(golden) }, snapshot);

        var whole = Enumerable.Range(0, 30).Select(h => Hour(nightCase.SearchStartUtc.AddHours(h))).ToList();
        var split = Assert.Single(PlanWith(new ConditionsSnapshot(whole)).Picks).Windows;

        Assert.Equal(2, split.Count);
        Assert.InRange((split[0].StartUtc - window.StartUtc).Duration(), TimeSpan.Zero, TimeTolerance);
        Assert.InRange((split[0].EndUtc - cloudFrom).Duration(), TimeSpan.Zero, TimeTolerance);
        Assert.InRange((split[1].StartUtc - cloudTo).Duration(), TimeSpan.Zero, TimeTolerance);
        Assert.InRange((split[1].EndUtc - window.EndUtc).Duration(), TimeSpan.Zero, TimeTolerance);

        // #178: a forecast that stops at the cloud leaves the rest of the night unknown, so not usable.
        var shortForecast = whole.Where(h => h.HourStartUtc < cloudFrom).ToList();
        var cut = Assert.Single(Assert.Single(PlanWith(new ConditionsSnapshot(shortForecast)).Picks).Windows);
        Assert.InRange((cut.EndUtc - cloudFrom).Duration(), TimeSpan.Zero, TimeTolerance);

        // #178: a forecast that starts after the cloud (fetched late in the night) leaves the hours before it unknown too.
        var lateForecast = whole.Where(h => h.HourStartUtc >= cloudTo).ToList();
        var late = Assert.Single(Assert.Single(PlanWith(new ConditionsSnapshot(lateForecast)).Picks).Windows);
        Assert.InRange((late.StartUtc - cloudTo).Duration(), TimeSpan.Zero, TimeTolerance);

        // A forecast that does not reach the night at all: the night counts by the astronomy alone (#77).
        var elsewhere = whole.Select(h => h with { HourStartUtc = h.HourStartUtc.AddDays(-5) }).ToList();
        var unchanged = Assert.Single(Assert.Single(PlanWith(new ConditionsSnapshot(elsewhere)).Picks).Windows);
        Assert.InRange((unchanged.StartUtc - window.StartUtc).Duration(), TimeSpan.Zero, TimeTolerance);
        Assert.InRange((unchanged.EndUtc - window.EndUtc).Duration(), TimeSpan.Zero, TimeTolerance);

        // Rain alone, under clear sky, spoils an hour the same way.
        var rainy = whole.Select(h => h.HourStartUtc >= cloudFrom && h.HourStartUtc < cloudTo ? h with { CloudCoverPercent = 5, PrecipitationMm = 1.0 } : h).ToList();
        Assert.Equal(2, Assert.Single(PlanWith(new ConditionsSnapshot(rainy)).Picks).Windows.Count);
    }

    [Fact]
    [Trait("Requirement", "PICK-003")]
    public void An_overcast_night_leaves_no_target_to_pick()
    {
        var golden = GoldenTargetWindows.Cases().Select(c => (GoldenWindowCase)c[0]).First(c => c.Windows.Length > 0);
        var nightCase = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var overcast = Enumerable.Range(0, 30).Select(h => new HourlyConditions(nightCase.SearchStartUtc.AddHours(h), 95, 15, 50, 2)).ToList();

        var plan = NightPlanner.Plan(GoldenNightSummary.SiteFor(nightCase), GoldenNightSummary.NightFor(nightCase),
            new[] { GoldenTargetWindows.TargetFor(golden) }, new ConditionsSnapshot(overcast));

        Assert.Empty(plan.Picks.Where(p => p.Windows.Count > 0));             // #77: a No-go night recommends nothing
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void The_latest_horizon_effective_on_the_night_is_the_one_used()
    {
        var nightCase = GoldenNightSummary.CaseFor("tenerife", "2026-03-20");
        var m13 = GoldenTargetWindows.AllTargets().Single(t => t.Id == "M13");
        static Horizon Constant(string from, double altitude) =>
            new(DateOnly.Parse(from), new[] { new HorizonPoint(0, altitude), new HorizonPoint(180, altitude) });
        var site = GoldenNightSummary.SiteFor(nightCase);
        var night = GoldenNightSummary.NightFor(nightCase);

        var withHorizons = NightPlanner.Plan(
            site with { Horizons = new[] { Constant("2026-06-01", 80), Constant("2026-01-01", 25), Constant("2025-01-01", 70) } },
            night, new[] { m13 });
        var withFlat25 = NightPlanner.Plan(site with { MinAltitudeDeg = 25 }, night, new[] { m13 });

        Assert.Equal(withFlat25.Picks[0].UsableHours, withHorizons.Picks[0].UsableHours, 6);
        Assert.True(withHorizons.Picks[0].UsableHours > 0);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "PICK-003")]
    public void Usable_hours_are_the_sum_of_the_windows(GoldenWindowCase golden)
    {
        var (plan, _) = PlanFor(golden);

        var pick = Assert.Single(plan.Picks);
        // two window edges, each within a minute
        Assert.InRange(pick.UsableHours, golden.UsableHours - 2.0 * golden.Windows.Length / 60.0 - 1e-9,
            golden.UsableHours + 2.0 * golden.Windows.Length / 60.0 + 1e-9);
    }
}
