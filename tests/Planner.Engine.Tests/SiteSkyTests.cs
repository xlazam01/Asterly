using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

public sealed record GoldenReachCase(double DeclinationDeg, double HorizonHours, double FlatHours)
{
    public override string ToString() => $"dec {DeclinationDeg}";
}

/// <summary>The Site page's open sky, declination reach (against Astropy, tools/golden/site_reach.py) and tonight's horizon cost.</summary>
public class SiteSkyTests
{
    private sealed record GoldenSite(double LatitudeDeg, double LongitudeDeg, double ElevationM);

    private sealed record GoldenFile(GoldenSite Site, GoldenHorizon Horizon, double FlatDeg, GoldenReachCase[] Cases);

    private static readonly Lazy<GoldenFile> File = new(() => JsonSerializer.Deserialize<GoldenFile>(
        System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "site_reach.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);

    public static IEnumerable<object[]> Cases() => File.Value.Cases.Select(c => new object[] { c });

    private static readonly DateOnly After = new(2026, 3, 1);

    private static Site Flat(double minimum = 30) =>
        new("prague", File.Value.Site.LatitudeDeg, File.Value.Site.LongitudeDeg, File.Value.Site.ElevationM, "Europe/Prague", minimum);

    private static Site WithHorizon()
    {
        var h = File.Value.Horizon;
        return Flat() with
        {
            Horizons = new[] { new Horizon(DateOnly.Parse(h.EffectiveFrom), h.Points.Select(p => new HorizonPoint(p.AzimuthDeg, p.AltitudeDeg)).ToList()) },
        };
    }

    /// <summary>The engine samples once a sidereal minute without interpolating the crossings, so two edges may be off by a minute each.</summary>
    private const double Tolerance = 0.05;

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "PICK-006")]
    public void Reach_matches_astropy_with_the_horizon_and_with_the_flat_minimum(GoldenReachCase golden)
    {
        Assert.Equal(Thresholds.Default.HorizonFloorDeg, File.Value.Horizon.FloorDeg);
        var withHorizon = SiteSky.Reach(WithHorizon(), After).Single(r => r.DeclinationDeg == golden.DeclinationDeg);
        var flat = SiteSky.Reach(Flat(File.Value.FlatDeg), After).Single(r => r.DeclinationDeg == golden.DeclinationDeg);

        Assert.Equal(golden.HorizonHours, withHorizon.Hours, Tolerance);
        Assert.Equal(golden.FlatHours, flat.Hours, Tolerance);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "PICK-006")]
    public void One_declinations_reach_matches_astropy_as_the_whole_chart_does(GoldenReachCase golden)
    {
        // #297: the Projects page asks for one target's declination; it must agree with the chart and with Astropy.
        Assert.Equal(golden.HorizonHours, SiteSky.ReachOf(WithHorizon(), After, golden.DeclinationDeg).Hours, Tolerance);
        Assert.Equal(golden.FlatHours, SiteSky.ReachOf(Flat(File.Value.FlatDeg), After, golden.DeclinationDeg).Hours, Tolerance);
    }

    [Fact]
    [Trait("Requirement", "PICK-003")]
    public void A_target_is_possible_at_a_site_only_when_it_clears_the_limit_for_the_smallest_window()
    {
        // #297: from Prague with a flat 30 degrees, dec -40 never rises above it; dec 0 does for hours. Golden: 0 h and over 5 h.
        Assert.False(SiteSky.Possible(SiteSky.ReachOf(Flat(), After, -40)));
        Assert.True(SiteSky.Possible(SiteSky.ReachOf(Flat(), After, 0)));
        // A stretch shorter than the smallest usable window does not count either.
        Assert.False(SiteSky.Possible(new DeclinationReach(-30, 0.9, false)));
        Assert.True(SiteSky.Possible(new DeclinationReach(-30, 1.0, false)));
    }

    [Fact]
    public void A_declination_that_never_goes_under_the_limit_never_sets()
    {
        var reach = SiteSky.Reach(Flat(), After);

        Assert.True(reach.Single(r => r.DeclinationDeg == 85).NeverSets);
        Assert.False(reach.Single(r => r.DeclinationDeg == 40).NeverSets);
        Assert.Equal(181, reach.Count);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void From_its_date_the_limit_is_the_higher_of_the_horizon_and_the_floor()
    {
        var before = new DateOnly(2026, 1, 15);

        Assert.Equal(30, SiteSky.LimitAt(WithHorizon(), before, 180));
        Assert.Equal(60, SiteSky.LimitAt(WithHorizon(), After, 180));
        Assert.Equal(20, SiteSky.LimitAt(WithHorizon(), After, 0));      // the Horizon is 10 degrees there, under the floor
    }

    [Fact]
    public void A_flat_limit_leaves_one_minus_its_sine_of_the_sky_open()
    {
        Assert.Equal(0.5, SiteSky.OpenFraction(Flat(30), After), 6);
        Assert.Equal(1.0, SiteSky.OpenFraction(Flat(0), After), 6);
        Assert.Equal(5, SiteSky.OpenScore(0.5));
        Assert.Equal(9, SiteSky.OpenScore(0.999));
        Assert.Equal(10, SiteSky.OpenScore(1.0));
    }

    [Fact]
    public void Sectors_give_the_mean_limit_from_north_clockwise()
    {
        var sectors = SiteSky.Sectors(WithHorizon(), After);

        Assert.Equal(new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }, sectors.Select(s => s.Name));
        Assert.True(sectors.Single(s => s.Name == "S").MeanLimitDeg > 50);
        Assert.Equal(30, SiteSky.Sectors(Flat(), After).Single(s => s.Name == "E").MeanLimitDeg, 6);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void Tonight_the_clear_hours_hold_every_usable_hour_and_the_rest_is_behind_the_horizon()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-03-20");
        var site = GoldenNightSummary.SiteFor(golden) with { Horizons = WithHorizon().Horizons };
        var night = GoldenNightSummary.NightFor(golden);
        var targets = GoldenTargetWindows.AllTargets();
        var plan = NightPlanner.Plan(site, night, targets);

        var costs = SiteSky.Tonight(site, plan.Night, targets);

        foreach (var cost in costs)
        {
            var pick = plan.Picks.Single(p => p.Target.Id == cost.TargetId);
            Assert.True(cost.ClearHours >= pick.UsableHours - 0.02, cost.TargetId);
            Assert.True(cost.ClearHours <= cost.AboveGroundHours + 1e-9, cost.TargetId);
            Assert.Equal(cost.AboveGroundHours - cost.ClearHours, cost.BehindHours, 9);
        }

        // M8 stays low in the south, where the tall obstruction stands: it is up but never clears the horizon.
        var m8 = costs.Single(c => c.TargetId == "M8");
        Assert.True(m8.AboveGroundHours > 0 && m8.ClearHours == 0);
    }

    [Fact]
    public void A_site_with_no_open_horizon_at_zero_costs_nothing()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-03-20");
        var site = GoldenNightSummary.SiteFor(golden) with { MinAltitudeDeg = 0 };
        var night = GoldenNightSummary.NightFor(golden);
        var plan = NightPlanner.Plan(site, night);

        var costs = SiteSky.Tonight(site, plan.Night, GoldenTargetWindows.AllTargets());

        Assert.All(costs, c => Assert.Equal(0, c.BehindHours, 9));
    }
}
